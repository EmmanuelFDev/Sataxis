namespace SATAxis.Application.DynamicQueries;

public sealed class AccessRemediationApprovalDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid AccessRemediationTaskId { get; init; }
    public Guid ApproverSysUserId { get; init; }
    public DateTimeOffset ApprovedAt { get; init; }
    public string Comment { get; init; } = string.Empty;
}
