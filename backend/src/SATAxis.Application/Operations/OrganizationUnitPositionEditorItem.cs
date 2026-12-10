namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitPositionEditorItem(
    Guid Id,
    Guid OrganizationUnitId,
    Guid PositionId,
    string PositionCode,
    string PositionName,
    string RowVersion,
    bool DeletionPending,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    IReadOnlyList<OrganizationUnitPositionLaborRoleItem> LaborRoles
);
