namespace SATAxis.Application.DynamicQueries;

public sealed class ExecutionQueueItemResourceDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ExecutionQueueItemId { get; init; }
    public string ResourceKey { get; init; } = string.Empty;
    public string AccessMode { get; init; } = string.Empty;
    public bool IsPrimary { get; init; }
    public long ResourceSequence { get; init; }
    public string SafeDescription { get; init; } = string.Empty;
}
