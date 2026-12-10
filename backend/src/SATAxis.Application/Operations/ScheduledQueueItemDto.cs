using System.Text.Json.Serialization;
namespace SATAxis.Application.Operations;

public sealed record ScheduledQueueItemDto(
    Guid Id,
    string Name,
    string Module,
    string ScheduleType,
    bool IsEnabled,
    DateTimeOffset? NextRunAt,
    DateTimeOffset? LastRunAt,
    string LastResultMessage,
    string Status,
    string QueueState,
    bool CanCancel,
    bool CanPause,
    bool CanRunNow,
    string Source,
    bool DeletionPending = false,
    IReadOnlyList<GovernedOperationSummaryDto>? GovernedOperations = null
)
{
    public bool CanConfigureReport { get; init; } = true;
}
