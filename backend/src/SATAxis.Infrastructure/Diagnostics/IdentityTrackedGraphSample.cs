namespace SATAxis.Infrastructure.Diagnostics;

// Foto anterior a una detección. Los ordinales son locales al informe, no IDs de negocio.
// Las navegaciones/FK describen el modelo, no enlaces cargados ni lecturas externas.
internal sealed record IdentityTrackedGraphSample(
    Guid ConnectorId,
    long IdentityScopeOrdinal,
    int DetectionOrdinal,
    string Phase,
    int TrackedEntities,
    int OmittedEntityTypes,
    IReadOnlyList<IdentityTrackedEntityType> EntityTypes);
