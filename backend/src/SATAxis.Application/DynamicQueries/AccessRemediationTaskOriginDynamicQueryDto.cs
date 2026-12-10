namespace SATAxis.Application.DynamicQueries;

public sealed class AccessRemediationTaskOriginDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ExecutionQueueItemId { get; init; }
    public Guid AccessRemediationTaskId { get; init; }
}
