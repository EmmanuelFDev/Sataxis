namespace SATAxis.Domain.Entities;

/// <summary>Decisión operativa conservada aunque el desvío vuelva a aparecer.</summary>
public sealed record AccessDeviationStateChange(DateTimeOffset ChangedAt, string PreviousStatus, string Status,
    string Notes, DateTimeOffset? EvidenceAt, DateTimeOffset? ResolvedAt, Guid? SourceDeviationId,
    Guid? CertificationCampaignRunId);
