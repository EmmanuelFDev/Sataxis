namespace SATAxis.Application.Operations;

public sealed record BusinessProcessResponse(
    Guid Id,
    Guid? CompanyId,
    string Code,
    string Name,
    string Description,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    byte[] RowVersion
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
