namespace SATAxis.Application.DynamicQueries;

public sealed class AccessChangeEntitySnapshotDynamicQueryDto
{
    public DateTimeOffset CreatedAt { get; init; }
    public bool IsDeleted { get; init; }
    public byte[] RowVersion { get; init; } = Array.Empty<byte>();
    public Guid ExecutionQueueItemId { get; init; }
    public Guid? RebasedFromExecutionQueueItemId { get; init; }
    public string EntityType { get; init; } = string.Empty;
    public int Revision { get; init; }
    public string BaseSnapshotHash { get; init; } = string.Empty;
    public string EffectiveSnapshotHash { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset? AppliedAt { get; init; }
    public DateTimeOffset? RevertedAt { get; init; }
}
