using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ScheduledQueueOverviewDto(
    int Total,
    IReadOnlyList<ScheduledQueueItemDto> Items,
    IReadOnlyList<ScheduledRunningItemDto> Running,
    bool Paused,
    string Message,
    int Page = 1,
    int PageSize = 50
);
