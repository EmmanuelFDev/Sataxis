namespace SATAxis.Infrastructure.Services;

internal sealed record CertificationEvidenceCaptureCounts(
    Guid ConnectorRunId,
    int IdentityCount,
    int AccountCount,
    int TechnicalAccessCount
);
