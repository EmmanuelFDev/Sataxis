using System.Text.Json;
using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignRunSummary(
    Guid Id,
    Guid CampaignId,
    string CampaignName,
    string RunNumber,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    int TotalItems,
    int CompliantCount,
    int MissingCount,
    int ExcessCount,
    int OrphanCount,
    int ForbiddenCount,
    int RemediationCount,
    string EvaluationVersion,
    string Message,
    int EvaluatedCount = 0,
    int NotEvaluableCount = 0,
    string EvidenceStatus = "None",
    int AvailableEvidenceSourceCount = 0,
    int UnavailableEvidenceSourceCount = 0,
    Guid? RetryOfRunId = null,
    int DeviationCount = 0,
    string SystemTimeZoneId = "",
    DateTimeOffset? VerifiedAt = null,
    string VerificationComment = "",
    bool CanVerify = false,
    string RowVersion = "",
    string ExecutionMode = CertificationSchedulingPolicy.RunNow,
    Guid? ExecutionQueueItemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    CertificationCampaignRunLiveProgress? Progress = null,
    string CampaignCode = "",
    string Code = "",
    Guid? LatestRetryQueueItemId = null,
    int AccessCount = 0,
    int IncidentCount = 0,
    int CompliantAccessCount = 0,
    bool CampaignDeleted = false
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public int RetryableDiscoverySourceCount { get; init; }
}
