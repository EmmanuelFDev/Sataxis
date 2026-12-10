namespace SATAxis.Application.Operations;

public sealed record PersonAdditionalLaborRoleAssignmentDetailItem(
    Guid Id,
    Guid LaborRoleId,
    string Name,
    string Code,
    bool IsPrimary,
    Guid? PersonOrganizationalAssignmentId,
    string Status,
    string AssignmentSource,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    string Criticality,
    string Notes,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations
);
