namespace SATAxis.Application.DynamicQueries;

public sealed class DetectedAccountDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ConnectorRunId { get; init; }
    public string ExternalId { get; init; } = string.Empty;
    public Guid? AccountId { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public string Username { get; init; } = string.Empty;
    public string Domain { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public bool IsPrivileged { get; init; }
    public DateTimeOffset? LastLoginAt { get; init; }
}
