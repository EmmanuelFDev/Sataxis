using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ScheduledRunningItemDto(
    Guid Id,
    Guid? ScheduledJobId,
    DateTimeOffset? StartedAt,
    string Status,
    string ResultMessage,
    string DetailsJson,
    string Source
);
