namespace SATAxis.Application.Operations;

public sealed record AccountGovernedStateDto(
    Guid EntityId,
    string Status,
    DateTimeOffset? UpdatedAt,
    byte[] RowVersion,
    bool IsDeleted,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
