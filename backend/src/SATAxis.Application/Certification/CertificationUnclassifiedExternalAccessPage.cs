namespace SATAxis.Application.Certification;

public sealed record CertificationUnclassifiedExternalAccessPage(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<CertificationUnclassifiedExternalAccessView> Items
);
