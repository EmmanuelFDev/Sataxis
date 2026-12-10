namespace SATAxis.Application.Operations;

public sealed record AccessRemediationOperationalPage(
    IReadOnlyList<AccessRemediationOperationalRow> Items,
    int Total,
    int Page,
    int PageSize,
    AccessRemediationOperationalTotals Totals);
