namespace SATAxis.Application.DynamicQueries;

public sealed class AccountDiscoveryExecutionDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid CertificationCampaignRunId { get; init; }
    public Guid ConnectorId { get; init; }
    public Guid? InheritedExecutionId { get; init; }
    public string SourceRevision { get; init; } = string.Empty;
    public string ExternalScope { get; init; } = string.Empty;
    public string ExternalAccountIdType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
    public long EnumeratedCount { get; init; }
    public long ComparedCount { get; init; }
    public long BatchCount { get; init; }
    public long ElapsedMilliseconds { get; init; }
    public bool EnumerationComplete { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}
