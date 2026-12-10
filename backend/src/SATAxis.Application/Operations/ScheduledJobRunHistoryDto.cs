using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ScheduledJobRunHistoryDto(
    Guid JobId,
    string Name,
    string Module,
    string Status,
    IReadOnlyList<ScheduledJobRunHistoryItemDto> Items,
    int Total,
    int Page,
    int PageSize
);
