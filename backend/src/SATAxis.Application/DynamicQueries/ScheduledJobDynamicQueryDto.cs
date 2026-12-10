namespace SATAxis.Application.DynamicQueries;

public sealed class ScheduledJobDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string JobType { get; init; } = string.Empty;
    public string ScheduleType { get; init; } = string.Empty;
    public string CronExpression { get; init; } = string.Empty;
    public bool IsEnabled { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset? LastRunAt { get; init; }
    public DateTimeOffset? NextRunAt { get; init; }
    public string LastResultMessage { get; init; } = string.Empty;
}
