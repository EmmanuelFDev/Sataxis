namespace SATAxis.Application.DynamicQueries;

public sealed class ScheduledJobRunDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid ScheduledJobId { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public string ResultMessage { get; init; } = string.Empty;
}
