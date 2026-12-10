using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ScheduledJobRunHistoryItemDto(
    Guid Id,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    string Status,
    string ResultMessage,
    string DetailsJson
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
