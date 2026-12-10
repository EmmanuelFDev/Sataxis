namespace SATAxis.Application.Operations;

public sealed record AccessChangeOperationalPage(
    IReadOnlyList<AccessChangeTaskDto> Items,
    int Total,
    int Page,
    int PageSize,
    AccessChangeOperationalTotals Totals);
