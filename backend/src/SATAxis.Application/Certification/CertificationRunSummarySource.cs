namespace SATAxis.Application.Certification;

/// <summary>Escalares necesarios para el resumen; no representa la entidad histórica completa.</summary>
public sealed class CertificationRunSummarySource
{
    public long Id { get; set; }
    public Guid PublicId { get; set; }
    public Guid CampaignId { get; set; }
    public string CampaignName { get; set; } = "";
    public string CampaignCode { get; set; } = "";
    public bool CampaignDeleted { get; set; }
    public string RunNumber { get; set; } = "";
    public string Status { get; set; } = "";
    public string StatusLabel { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int TotalItems { get; set; }
    public int CompliantCount { get; set; }
    public int MissingCount { get; set; }
    public int ExcessCount { get; set; }
    public int OrphanCount { get; set; }
    public int ForbiddenCount { get; set; }
    public int RemediationCount { get; set; }
    public string EvaluationVersion { get; set; } = "";
    public string ErrorMessage { get; set; } = "";
    public int EvaluatedCount { get; set; }
    public int NotEvaluableCount { get; set; }
    public string EvidenceStatus { get; set; } = "";
    public int AvailableEvidenceSourceCount { get; set; }
    public int UnavailableEvidenceSourceCount { get; set; }
    public string SystemTimeZoneIdSnapshot { get; set; } = "";
    public DateTimeOffset? VerifiedAt { get; set; }
    public string VerificationComment { get; set; } = "";
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? ScheduledOccurrenceAt { get; set; }
    public int? RecurrenceRevision { get; set; }
    public long? RetryOfCertificationCampaignRunId { get; set; }
    public string ScopeSnapshotJson { get; set; } = "{}";
    public string SummaryJson { get; set; } = "{}";
    public int AccessCount { get; set; }
    public int CompliantAccessCount { get; set; }
    public int DeviationCount { get; set; }
}
