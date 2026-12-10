namespace SATAxis.Application.Operations;

public sealed record PersonOrganizationalAssignmentDetailItem(
    Guid Id,
    Guid PositionId,
    string Name,
    string Code,
    bool IsPrimary,
    Guid OrganizationUnitPositionId,
    Guid OrganizationUnitId,
    string OrganizationUnitCode,
    string OrganizationUnitName,
    string OrganizationUnitTypeCode,
    string OrganizationUnitTypeName,
    string Status,
    string AssignmentSource,
    string? ClosureReason,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    string Criticality,
    bool IsHistorical,
    bool OrganizationUnitPositionDeleted,
    bool OrganizationUnitDeleted,
    bool OrganizationUnitTypeDeleted,
    bool PositionDeleted,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    string RowVersion = ""
);
