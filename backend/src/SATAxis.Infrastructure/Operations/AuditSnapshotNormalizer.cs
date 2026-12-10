using System.Text.Json;
namespace SATAxis.Infrastructure.Operations;

/// <summary>
/// Obtiene el estado de negocio comparable de una evidencia de auditoría.
/// Reconoce el contrato canónico vigente y conserva lectura retrocompatible de
/// los envoltorios históricos producidos antes de su estandarización.
/// </summary>
internal static class AuditSnapshotNormalizer
{
    private static readonly string[] LegacySnapshotProperties =
        ["definition", "profile", "attributes", "proposal", "proposed", "campaign", "target", "assignment"];

    private static readonly HashSet<string> EnvelopeMetadata = new(StringComparer.OrdinalIgnoreCase)
    {
        "context", "taskId", "scopes", "operations", "reasonRequirements",
        "updateIntent", "intent", "baseRowVersion", "metadata", "outcome",
        "requestedProperties", "changedProperties", "status", "deletedAt",
        "executionQueueItemId", "affectedWorkCount", "retainedWorkCount",
        "previousTechnicalPlatformId", "technicalPlatformId", "reclassifiedAccountIds"
    };

    internal static JsonElement Normalize(JsonElement value, bool isActionPolicy = false)
    {
        if (value.ValueKind != JsonValueKind.Object) return value;

        // Contrato actual: Snapshot siempre contiene exclusivamente el estado de negocio.
        if (Property(value, "snapshot") is { ValueKind: JsonValueKind.Object } snapshot)
            return snapshot;

        // Compatibilidad con registros anteriores cuyo envoltorio dependía del productor.
        foreach (var propertyName in LegacySnapshotProperties)
        {
            if (TryLegacyEnvelope(value, propertyName, out var legacy)) return legacy;
        }

        if (isActionPolicy)
        {
            if (Property(value, "definition") is { ValueKind: JsonValueKind.Object } definition)
                return definition;
            if (Property(value, "configuration") is { ValueKind: JsonValueKind.Object } configuration)
                return configuration;
        }

        return value;
    }

    private static bool TryLegacyEnvelope(JsonElement root, string snapshotProperty, out JsonElement snapshot)
    {
        snapshot = Property(root, snapshotProperty);
        if (snapshot.ValueKind != JsonValueKind.Object) return false;

        return root.EnumerateObject().All(property =>
            property.Name.Equals(snapshotProperty, StringComparison.OrdinalIgnoreCase)
            || EnvelopeMetadata.Contains(property.Name));
    }

    private static JsonElement Property(JsonElement value, string name) => value.EnumerateObject()
        .FirstOrDefault(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
}
