namespace SATAxis.Application.Certification;

public sealed record CertificationRunCoverage(
    IReadOnlyList<CertificationRunCoverageRow> Platforms,
    IReadOnlyList<CertificationRunCoverageRow> OrganizationUnits
);
