namespace SATAxis.Application.Certification;

public sealed record CertificationPersonResultPage(
    Guid RunId,
    int Page,
    int PageSize,
    int TotalCount,
    CertificationPersonResultCounts Counts,
    IReadOnlyList<CertificationPersonResult> Items,
    int MaximumDeviationCount = 0
);
