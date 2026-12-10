namespace SATAxis.Application.Certification;

public sealed record CertificationPersonResult(
    CertificationPersonContextSnapshot Person,
    CertificationPersonResultMetrics Metrics,
    bool HistoricalContextAvailable
);
