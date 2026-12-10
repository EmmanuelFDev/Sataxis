namespace SATAxis.Application.Batch;

public sealed record AccessEntityImpactPopulation(
    long EntityId,
    string EntityType,
    string EntityName,
    IReadOnlyList<long> PersonIds
);
