using System.Text.Json.Serialization;

namespace SATAxis.Application.Auditing;

/// <summary>
/// Evidencia canónica de un estado de negocio auditable. El snapshot queda
/// separado del contexto operativo para que los comparadores nunca confundan
/// metadatos de gobierno con propiedades modificadas.
/// </summary>
public sealed record AuditSnapshotEvidence<TSnapshot>(
    [property: JsonPropertyName("snapshot")] TSnapshot Snapshot);

/// <summary>
/// Evidencia canónica con contexto tipado. El contexto conserva información
/// operativa (por ejemplo tarea, alcances o requisitos) sin formar parte del diff.
/// </summary>
public sealed record AuditSnapshotEvidence<TSnapshot, TContext>(
    [property: JsonPropertyName("snapshot")] TSnapshot Snapshot,
    [property: JsonPropertyName("context")] TContext Context);

public static class AuditEvidence
{
    public static AuditSnapshotEvidence<TSnapshot> Capture<TSnapshot>(TSnapshot snapshot)
        where TSnapshot : notnull => new(snapshot);

    public static AuditSnapshotEvidence<TSnapshot, TContext> Capture<TSnapshot, TContext>(
        TSnapshot snapshot,
        TContext context)
        where TSnapshot : notnull
        where TContext : notnull => new(snapshot, context);
}
