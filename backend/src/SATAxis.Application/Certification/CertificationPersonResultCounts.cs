namespace SATAxis.Application.Certification;

public sealed record CertificationPersonResultCounts(
    int Total,
    int CertifiedWithoutFindings,
    int WithFindings,
    int CoverageIncomplete,
    int NoApplicableAccess
);
