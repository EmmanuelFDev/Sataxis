namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueProgressUpdateDto(
    Guid QueueItemId,
    DateTimeOffset OccurredAt,
    string Status,
    int ProgressPercent,
    long ProgressCurrent,
    long ProgressTotal,
    string ProgressMessage
);
