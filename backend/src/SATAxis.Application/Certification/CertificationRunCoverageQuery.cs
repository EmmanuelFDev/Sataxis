namespace SATAxis.Application.Certification;

public sealed record CertificationRunCoverageQuery(
    string Dimension = "platform",
    int Page = 1,
    int PageSize = 5,
    string Search = "",
    string SortBy = "label",
    string SortDir = "asc"
);

public sealed record CertificationRunCoveragePage(
    Guid RunId,
    string Dimension,
    int Page,
    int PageSize,
    int Total,
    int UnfilteredTotal,
    IReadOnlyList<CertificationRunCoverageRow> Items
);
