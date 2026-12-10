using System.Text.Json;
using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

/// <summary>Conserva la decisión junto al resultado histórico, sin alterar su estado ni su evidencia.</summary>
public static class OperationalRecoveryMetadata
{
    public const int CurrentVersion = 1;
    public const string PropertyName = "operationalRecovery";
    // Marcador consultable por SQL. Sólo se publica junto a la decisión auditada,
    // en una operación terminal; nunca autoriza una escritura en la plataforma.
    public const string WaitingReasonCode = "OperabilityRecovered";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static OperationalRecoveryInfo? Read(string? resultJson, Guid executionQueueItemId)
    {
        if (string.IsNullOrWhiteSpace(resultJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(resultJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(PropertyName, out var property)) return null;
            var value = property.Deserialize<OperationalRecoveryInfo>(Json);
            return value is { Version: CurrentVersion, IncidentsRemainOpen: true }
                && value.ExecutionQueueItemId == executionQueueItemId && executionQueueItemId != Guid.Empty
                && value.RecoveredBySysUserId != Guid.Empty && value.RecoveredAt != default
                && !string.IsNullOrWhiteSpace(value.Reason)
                && !string.IsNullOrWhiteSpace(value.PreviousStatus) ? value : null;
        }
        catch (JsonException) { return null; }
    }

    public static bool IsRecovered(string? resultJson, Guid executionQueueItemId)
        => Read(resultJson, executionQueueItemId) is not null;

    public static string Record(string? resultJson, OperationalRecoveryInfo decision)
    {
        if (decision.Version != CurrentVersion || decision.ExecutionQueueItemId == Guid.Empty
            || decision.RecoveredBySysUserId == Guid.Empty || decision.RecoveredAt == default
            || string.IsNullOrWhiteSpace(decision.Reason)
            || string.IsNullOrWhiteSpace(decision.PreviousStatus) || !decision.IncidentsRemainOpen)
            throw new ArgumentException("La decisión de recuperación no conserva su autor, motivo o alcance.", nameof(decision));

        JsonNode? previous;
        try { previous = string.IsNullOrWhiteSpace(resultJson) ? null : JsonNode.Parse(resultJson); }
        catch (JsonException) { previous = JsonValue.Create(resultJson); }
        var result = previous as JsonObject ?? new JsonObject { ["resultBeforeRecovery"] = previous };
        if (result.ContainsKey(PropertyName))
            throw new InvalidOperationException("El resultado ya conserva una decisión de recuperación y no puede sobrescribirse.");
        result[PropertyName] = JsonSerializer.SerializeToNode(decision, Json);
        return result.ToJsonString(Json);
    }
}
