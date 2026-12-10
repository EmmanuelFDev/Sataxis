namespace SATAxis.Application.DynamicQueries;

public sealed class ExecutionQueueItemDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? ParentExecutionQueueItemId { get; init; }
    public Guid? PredecessorExecutionQueueItemId { get; init; }
    public Guid? WaitingForExecutionQueueItemId { get; init; }
    public Guid? RequestedBySysUserId { get; init; }
    public string JobType { get; init; } = string.Empty;
    public string QueueName { get; init; } = string.Empty;
    public string OperationType { get; init; } = string.Empty;
    public int OperationVersion { get; init; }
    public string EntityType { get; init; } = string.Empty;
    public long? EntitySequence { get; init; }
    public string CorrelationId { get; init; } = string.Empty;
    public string Priority { get; init; } = string.Empty;
    public int PriorityWeight { get; init; }
    public string RequestSource { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int Attempts { get; init; }
    public int MaxAttempts { get; init; }
    public DateTimeOffset AvailableAt { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public string LockedByWorkerName { get; init; } = string.Empty;
    public DateTimeOffset? LockedUntil { get; init; }
    public DateTimeOffset? LastHeartbeatAt { get; init; }
    public DateTimeOffset? LastProgressAt { get; init; }
    public long ProgressCurrent { get; init; }
    public long ProgressTotal { get; init; }
    public int ProgressPercent { get; init; }
    public string ProgressMessage { get; init; } = string.Empty;
    public bool PauseRequested { get; init; }
    public DateTimeOffset? PausedAt { get; init; }
    public string PauseReason { get; init; } = string.Empty;
    public bool CancelRequested { get; init; }
    public DateTimeOffset? CancelRequestedAt { get; init; }
    public string CancelReason { get; init; } = string.Empty;
    public string WaitingForResource { get; init; } = string.Empty;
    public string WaitingReasonCode { get; init; } = string.Empty;
    public string BaseSnapshotHash { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
}
