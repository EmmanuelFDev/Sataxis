using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Services;

internal sealed record CertificationRunItemViews(
    IReadOnlyList<CertificationEvaluation> Evaluations,
    IReadOnlyList<CertificationAccessDeviationView> Deviations,
    IReadOnlyList<CertificationAccessRemediationView> Remediations
);
