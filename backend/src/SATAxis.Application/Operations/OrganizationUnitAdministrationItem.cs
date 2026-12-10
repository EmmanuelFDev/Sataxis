namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitAdministrationItem(
    Guid Id,
    string Code,
    string Name,
    Guid OrganizationUnitTypeId,
    string TypeCode,
    string TypeName,
    Guid? CompanyId,
    Guid? ParentOrganizationUnitId,
    Guid? ResponsiblePersonId,
    string Status,
    string Description,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    Guid? ReconciliationTaskId,
    string RowVersion,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public bool CreationPending { get; init; }
}
