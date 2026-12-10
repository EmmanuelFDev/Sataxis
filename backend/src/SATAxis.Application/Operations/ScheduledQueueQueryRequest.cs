namespace SATAxis.Application.Operations;

public sealed record ScheduledQueueQueryRequest(
    int Page = 1,
    int PageSize = 50,
    string? Search = null,
    string Filter = "all",
    string SortBy = "name",
    string SortDir = "asc",
    Guid? ItemId = null,
    string? Source = null
);
