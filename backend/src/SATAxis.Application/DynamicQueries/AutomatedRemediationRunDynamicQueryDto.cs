namespace SATAxis.Application.DynamicQueries;

public sealed class AutomatedRemediationRunDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid AccessRemediationTaskId { get; init; }
    public Guid? ConnectorId { get; init; }
    public string Operation { get; init; } = string.Empty;
    public bool IsDryRun { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset? ExecutedAt { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
}
