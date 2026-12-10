namespace SATAxis.Application.DynamicQueries;

public sealed class WorkerControlCommandDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid? RequestedBySysUserId { get; init; }
    public string CommandType { get; init; } = string.Empty;
    public string TargetWorkerName { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset? AcknowledgedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public string ResultMessage { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
}
