namespace SATAxis.Application.DynamicQueries;

public sealed record DynamicEntityPaginationInfo(
    int Page,
    int Size,
    long? PageCount,
    long? RecordCount
);
