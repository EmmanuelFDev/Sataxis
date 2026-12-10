namespace SATAxis.Application.Common;

public sealed record PagedRequest(
    int Page = 1,
    int PageSize = 50,
    string? Search = null,
    string? SortBy = null,
    string? SortDir = null,
    IReadOnlyDictionary<string, string>? Filters = null
);
