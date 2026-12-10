using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record CloseAdministrativeRequest(
    [Required] string RowVersion, [Required] string ScopeVersion,
    [Required, StringLength(4000)] string Reason, bool AcknowledgeUnchangedOutcome);

public sealed record AdministrativeClosureInfo(int Version, Guid ExecutionQueueItemId,
    Guid ClosedBySysUserId, DateTimeOffset ClosedAt, string Reason, string ScopeVersion, int FailedJobs);

public sealed record AdministrativeClosureScopeAlias(string PreviousScopeVersion, string ScopeVersion,
    Guid ClosedBySysUserId, DateTimeOffset ClosedAt);

/// <summary>Decisión de seguimiento. No sustituye el resultado técnico ni autoriza ejecución.</summary>
public static class AdministrativeClosureMetadata
{
    public const string PropertyName = "administrativeClosures";
    private const string ScopeAliasesProperty = "administrativeClosureScopeAliases";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static bool HasLegacyScope(string resultJson)
    {
        try
        {
            var root = JsonNode.Parse(resultJson) as JsonObject;
            var history = root?[PropertyName] as JsonArray;
            return history?.LastOrDefault()?.Deserialize<AdministrativeClosureInfo>(Json) is { } closure
                && !string.IsNullOrWhiteSpace(closure.ScopeVersion)
                && !closure.ScopeVersion.StartsWith("S2:", StringComparison.Ordinal)
                && (root?[ScopeAliasesProperty] as JsonArray)?.Any(node => node?.Deserialize<AdministrativeClosureScopeAlias>(Json) is { } alias
                    && alias.PreviousScopeVersion == closure.ScopeVersion && alias.ClosedAt == closure.ClosedAt
                    && alias.ClosedBySysUserId == closure.ClosedBySysUserId
                    && alias.ScopeVersion?.StartsWith("S2:", StringComparison.Ordinal) == true) != true;
        }
        catch (JsonException) { return false; }
    }

    public static AdministrativeClosureInfo? Read(string? resultJson, Guid id, string scopeVersion, string? legacyScopeVersion = null)
    {
        try
        {
            var root = JsonNode.Parse(resultJson ?? "{}") as JsonObject;
            var history = root?[PropertyName] as JsonArray;
            var value = history?.LastOrDefault()?.Deserialize<AdministrativeClosureInfo>(Json);
            return value is { Version: 1, FailedJobs: > 0 } && value.ExecutionQueueItemId == id
                && id != Guid.Empty && value.ClosedBySysUserId != Guid.Empty && value.ClosedAt != default
                && !string.IsNullOrWhiteSpace(value.Reason)
                && (value.ScopeVersion == scopeVersion || legacyScopeVersion is not null && value.ScopeVersion == legacyScopeVersion
                    || (root?[ScopeAliasesProperty] as JsonArray)?.Any(node => node?.Deserialize<AdministrativeClosureScopeAlias>(Json) is { } alias
                        && alias.PreviousScopeVersion == value.ScopeVersion && alias.ScopeVersion == scopeVersion
                        && alias.ClosedBySysUserId == value.ClosedBySysUserId && alias.ClosedAt == value.ClosedAt) == true) ? value : null;
        }
        catch (JsonException) { return null; }
    }

    // Reconoce el mismo cierre en el formato nuevo, sin crear otra decisión ni alterar su autor o fecha.
    public static string AddScopeAlias(string resultJson, AdministrativeClosureInfo decision, string scopeVersion)
    {
        var root = JsonNode.Parse(resultJson) as JsonObject
            ?? throw new InvalidOperationException("El resultado no permite actualizar la versión del seguimiento.");
        var aliases = root[ScopeAliasesProperty] as JsonArray ?? new JsonArray();
        if (root.ContainsKey(ScopeAliasesProperty) && root[ScopeAliasesProperty] is not JsonArray)
            throw new InvalidOperationException("La versión del seguimiento no tiene un formato válido.");
        var alias = new AdministrativeClosureScopeAlias(decision.ScopeVersion, scopeVersion, decision.ClosedBySysUserId, decision.ClosedAt);
        if (aliases.Any(node => node?.Deserialize<AdministrativeClosureScopeAlias>(Json) == alias)) return resultJson;
        if (!root.ContainsKey(ScopeAliasesProperty)) root[ScopeAliasesProperty] = aliases;
        aliases.Add(JsonSerializer.SerializeToNode(alias, Json));
        return root.ToJsonString(Json);
    }

    public static string Record(string resultJson, AdministrativeClosureInfo decision)
    {
        JsonNode? previous;
        try { previous = JsonNode.Parse(string.IsNullOrWhiteSpace(resultJson) ? "{}" : resultJson); }
        catch (JsonException) { previous = JsonValue.Create(resultJson); }
        var result = previous as JsonObject ?? new JsonObject { ["resultBeforeAdministrativeClosure"] = previous };
        var history = result[PropertyName] as JsonArray ?? new JsonArray();
        if (!result.ContainsKey(PropertyName)) result[PropertyName] = history;
        if (result[PropertyName] is not JsonArray)
            throw new InvalidOperationException("El historial de cierres administrativos no es válido; se conserva sin cambios.");
        history.Add(JsonSerializer.SerializeToNode(decision, Json));
        return result.ToJsonString(Json);
    }

    public static string StateVersion(Guid id, string status, int attempts, int maxAttempts,
        string result, string error, string payload, DateTimeOffset? finishedAt)
    {
        // Sólo se excluye nuestra propia decisión: escribirla no cambia el alcance reconocido.
        try
        {
            var node = JsonNode.Parse(string.IsNullOrWhiteSpace(result) ? "{}" : result);
            if (node is JsonObject obj)
            {
                obj.Remove(PropertyName);
                obj.Remove(ScopeAliasesProperty);
                if (obj.Count == 1 && obj.ContainsKey("resultBeforeAdministrativeClosure"))
                    node = obj["resultBeforeAdministrativeClosure"];
            }
            result = node?.ToJsonString(Json) ?? "null";
        }
        catch (JsonException) { result = JsonSerializer.Serialize(result, Json); }
        return Hash(JsonSerializer.Serialize(new { id, status, attempts, maxAttempts, result, error, payload, finishedAt }, Json));
    }

    public static string StateVersion(ExecutionQueueItem item) => StateVersion(item.PublicId, item.Status,
        item.Attempts, item.MaxAttempts, item.ResultJson, item.ErrorMessage, item.PayloadJson, item.FinishedAt);

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
