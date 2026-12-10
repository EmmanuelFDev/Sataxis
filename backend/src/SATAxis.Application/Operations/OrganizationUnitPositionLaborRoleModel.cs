using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitPositionLaborRoleModel(
    Guid OrganizationUnitPositionId,
    IReadOnlyList<OrganizationUnitPositionLaborRoleItem> LaborRoles,
    Guid? ReconciliationTaskId = null,
    IReadOnlyList<GovernedOperationSummaryDto>? GovernedOperations = null
)
{
    public byte[] RowVersion { get; init; } = [];
}
