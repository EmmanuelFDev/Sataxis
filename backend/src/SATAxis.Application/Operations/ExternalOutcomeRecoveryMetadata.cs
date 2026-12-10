using System.Text.Json;
using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

public static class ExternalOutcomeRecoveryMetadata
{
    public const string PropertyName = "externalOutcomeRecovery";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static ExternalOutcomeRecoveryInfo? Read(string? resultJson, Guid originalId)
    {
        if (string.IsNullOrWhiteSpace(resultJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(resultJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(PropertyName, out var node)) return null;
            var value = node.Deserialize<ExternalOutcomeRecoveryInfo>(Json);
            return value is { Version: 1 } && value.OriginalExecutionQueueItemId == originalId && originalId != Guid.Empty
                && value.ObservationExecutionQueueItemId != Guid.Empty && value.ReviewedBySysUserId != Guid.Empty
                && value.ReviewedAt != default && !string.IsNullOrWhiteSpace(value.TargetFingerprint)
                && !string.IsNullOrWhiteSpace(value.Reason)
                && !string.IsNullOrWhiteSpace(value.EvidenceReference) ? value : null;
        }
        catch (JsonException) { return null; }
    }

    public static string Record(string? resultJson, ExternalOutcomeRecoveryInfo evidence)
    {
        var serialized = JsonSerializer.Serialize(evidence, Json);
        if (Read("{\"" + PropertyName + "\":" + serialized + "}", evidence.OriginalExecutionQueueItemId) is null)
            throw new InvalidOperationException("La resolución externa no conserva su autor, destino o evidencia.");
        JsonNode? previous;
        try { previous = string.IsNullOrWhiteSpace(resultJson) ? null : JsonNode.Parse(resultJson); }
        catch (JsonException) { previous = JsonValue.Create(resultJson); }
        var result = previous as JsonObject ?? new JsonObject { ["resultBeforeRecovery"] = previous };
        if (result.ContainsKey(PropertyName)) throw new InvalidOperationException("La reserva ya conserva su resolución y no puede sobrescribirse.");
        result[PropertyName] = JsonNode.Parse(serialized);
        return result.ToJsonString(Json);
    }
}
