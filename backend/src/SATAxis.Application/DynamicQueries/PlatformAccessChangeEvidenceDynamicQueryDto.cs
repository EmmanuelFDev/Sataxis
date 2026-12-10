namespace SATAxis.Application.DynamicQueries;

public sealed class PlatformAccessChangeEvidenceDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid? AccessRemediationTaskId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? ConnectorId { get; init; }
    public Guid? ExecutionQueueItemId { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? TechnicalPermissionId { get; init; }
    public Guid? TechnicalRoleId { get; init; }
    public string PlatformType { get; init; } = string.Empty;
    public string Operation { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public string CommandHash { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}
