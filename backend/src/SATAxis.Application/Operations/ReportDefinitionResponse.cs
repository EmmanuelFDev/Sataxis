namespace SATAxis.Application.Operations;

public sealed record ReportDefinitionResponse(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string Category,
    string DefaultFormat,
    string QueryType,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? DeletedAt,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    byte[] RowVersion
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
