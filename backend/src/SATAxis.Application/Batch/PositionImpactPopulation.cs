namespace SATAxis.Application.Batch;

public sealed record PositionImpactPopulation(
    long PositionId,
    string PositionName,
    IReadOnlyList<long> PersonIds
);
