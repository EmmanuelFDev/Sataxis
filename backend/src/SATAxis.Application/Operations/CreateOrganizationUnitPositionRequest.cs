using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record CreateOrganizationUnitPositionRequest(
    Guid OrganizationUnitId,
    Guid PositionId,
    string? OperationReason = null
);
