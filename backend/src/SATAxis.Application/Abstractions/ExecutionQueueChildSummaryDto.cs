namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueChildSummaryDto(
    int Total,
    int Pending,
    int Running,
    int Paused,
    int Completed,
    int Failed,
    int Rejected,
    int Cancelled,
    Guid? FirstUnfinishedChildPublicId,
    Guid? FirstFailedChildPublicId
)
{
    public int FailedRequiringAttention { get; init; } = Failed;
    public int HistoricalFailed { get; init; }
}
