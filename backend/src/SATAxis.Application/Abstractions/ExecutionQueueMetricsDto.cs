namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueMetricsDto(
    DateTimeOffset Utc,
    WorkerRuntimeSettingsDto? Settings,
    int Total,
    int Pending,
    int Running,
    int Paused,
    int CompletedToday,
    int FailedToday,
    int Retry,
    int CancelledToday,
    int WorkersOnline,
    DateTimeOffset? LastHeartbeatAt,
    int AverageDurationSeconds,
    IReadOnlyList<ExecutionQueueNameCountDto> ByQueue,
    IReadOnlyList<ExecutionQueueGroupMetricDto> ByType,
    IReadOnlyList<ExecutionQueueStatusCountDto> ByStatus,
    IReadOnlyList<ExecutionQueueItemDto> RunningItems,
    IReadOnlyList<ExecutionQueueItemDto> PendingItems,
    IReadOnlyList<ExecutionQueueItemLogDto> LastLogs,
    IReadOnlyList<WorkerNodeDto> Workers
)
{
    public bool? ProcessingPaused { get; init; }
    public IReadOnlyList<string>? DisabledQueues { get; init; }

    public ExecutionQueueMetricsDto ForConsole(bool canReadSettings, bool canReadLogs) => this with
    {
        ProcessingPaused = Settings?.Paused,
        DisabledQueues = Settings?.Queues.Where(queue => !queue.Enabled).Select(queue => queue.QueueName).ToArray(),
        Settings = canReadSettings ? Settings : null,
        Workers = canReadSettings ? Workers : [],
        LastLogs = canReadLogs ? LastLogs : []
    };
}
