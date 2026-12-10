using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record BulkCreateOrganizationUnitPositionsRequest(
    Guid OrganizationUnitId,
    IReadOnlyCollection<Guid> PositionIds,
    IReadOnlyCollection<Guid> LaborRoleIds,
    string? OperationReason = null
);
