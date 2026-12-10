namespace SATAxis.Application.Batch;

public sealed record RoleImpactPopulation(
    long TechnicalRoleId,
    string RoleName,
    int AffectedRoleCount,
    IReadOnlyList<long> PositionIds,
    IReadOnlyList<long> PersonIds
);
