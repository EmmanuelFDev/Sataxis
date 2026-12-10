namespace SATAxis.Infrastructure.Persistence;

internal sealed record AccessDeviationIdentity(
    string Key, string TargetKey, long? CompanyId, long? ConnectorId,
    string Category, string Comparison, DateTimeOffset EvidenceAt,
    DateTimeOffset DetectedAt, long? CertificationRunId);
