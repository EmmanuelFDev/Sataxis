namespace SATAxis.Application.Operations;

public sealed record ScheduledJobResponse(
    Guid Id,
    string Code,
    string Name,
    string JobType,
    string ScheduleType,
    string CronExpression,
    string ParametersJson,
    Guid? ConnectorId,
    string ConnectorName,
    bool IsEnabled,
    string Status,
    DateTimeOffset? LastRunAt,
    DateTimeOffset? NextRunAt,
    string LastResultMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? DeletedAt,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    byte[] RowVersion,
    IReadOnlyList<Guid>? NotificationRecipientUserIds = null
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public bool CanConfigureReport { get; init; } = true;
}
