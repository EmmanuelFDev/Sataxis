namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitPositionCreateResponse(bool Saved, Guid? Id, int CreatedCount, int LaborRoleCount,
    IReadOnlyList<Guid> Ids, int RequestedCount, AccessChangeTaskDto? GovernedTask = null);
