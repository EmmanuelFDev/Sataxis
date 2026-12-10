using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record PositionResponse(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string Criticality,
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
    bool ModelChangePending,
    Guid? ModelChangeTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    byte[] RowVersion
)
{
    public Guid? ResponsiblePersonId { get; init; }
    public string? ResponsiblePersonName { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
