namespace SATAxis.Application.DynamicQueries;

public sealed class SecurityMatrixApprovalDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid SecurityMatrixId { get; init; }
    public Guid SecurityMatrixVersionId { get; init; }
    public Guid ApproverSysUserId { get; init; }
    public string Decision { get; init; } = string.Empty;
    public string Comment { get; init; } = string.Empty;
    public DateTimeOffset DecidedAt { get; init; }
}
