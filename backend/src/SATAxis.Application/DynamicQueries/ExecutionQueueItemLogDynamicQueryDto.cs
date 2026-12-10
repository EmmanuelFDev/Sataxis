namespace SATAxis.Application.DynamicQueries;

public sealed class ExecutionQueueItemLogDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ExecutionQueueItemId { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public string Level { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}
