using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal sealed record CertificationEvaluationPersistenceResult(
    IReadOnlyList<CertificationItem> Items,
    IReadOnlyList<AccessDeviation> AccessDeviations
);
