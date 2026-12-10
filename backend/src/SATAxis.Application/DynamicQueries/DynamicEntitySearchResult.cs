namespace SATAxis.Application.DynamicQueries;

public sealed record DynamicEntitySearchResult(
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Records,
    DynamicEntityPaginationInfo PaginationInfo
);
