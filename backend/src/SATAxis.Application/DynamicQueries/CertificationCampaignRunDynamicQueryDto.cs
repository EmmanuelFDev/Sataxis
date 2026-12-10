namespace SATAxis.Application.DynamicQueries;

public sealed class CertificationCampaignRunDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid CertificationCampaignId { get; init; }
    public Guid? RetryOfCertificationCampaignRunId { get; init; }
    public string RunNumber { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string TriggerSource { get; init; } = string.Empty;
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public DateTimeOffset? ScheduledOccurrenceAt { get; init; }
    public int? RecurrenceRevision { get; init; }
    public string EvaluationVersion { get; init; } = string.Empty;
    public string SystemTimeZoneIdSnapshot { get; init; } = string.Empty;
    public int TotalItems { get; init; }
    public int EvaluatedCount { get; init; }
    public int CompliantCount { get; init; }
    public int MissingCount { get; init; }
    public int ExcessCount { get; init; }
    public int ForbiddenCount { get; init; }
    public int OrphanCount { get; init; }
    public int NotEvaluableCount { get; init; }
    public int RemediationCount { get; init; }
    public string EvidenceStatus { get; init; } = string.Empty;
    public int AvailableEvidenceSourceCount { get; init; }
    public int UnavailableEvidenceSourceCount { get; init; }
    public Guid? VerifiedBySysUserId { get; init; }
    public DateTimeOffset? VerifiedAt { get; init; }
    public string VerificationComment { get; init; } = string.Empty;
    public CertificationCampaignDynamicQueryDto? CertificationCampaign { get; init; }
    public CertificationCampaignRunDynamicQueryDto? RetryOfCertificationCampaignRun { get; init; }
}
