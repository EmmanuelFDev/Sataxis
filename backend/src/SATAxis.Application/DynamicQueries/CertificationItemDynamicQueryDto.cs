namespace SATAxis.Application.DynamicQueries;

public sealed class CertificationItemDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid CertificationCampaignId { get; init; }
    public Guid CertificationCampaignRunId { get; init; }
    public int SequenceNumber { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? TechnicalRoleId { get; init; }
    public Guid? TechnicalPermissionId { get; init; }
    public string AccessKind { get; init; } = string.Empty;
    public string AccessCode { get; init; } = string.Empty;
    public string AccessDisplayName { get; init; } = string.Empty;
    public string CanonicalAccessKey { get; init; } = string.Empty;
    public bool IsExpectedAccess { get; init; }
    public bool IsObservedAccess { get; init; }
    public string AccessComparisonResult { get; init; } = string.Empty;
    public string Criticality { get; init; } = string.Empty;
    public string EvaluationVersion { get; init; } = string.Empty;
    public DateTimeOffset? EvaluatedAt { get; init; }
    public string EvaluationExplanation { get; init; } = string.Empty;
    public string EvidencePackageItemReference { get; init; } = string.Empty;
    public CertificationCampaignDynamicQueryDto? CertificationCampaign { get; init; }
    public CertificationCampaignRunDynamicQueryDto? CertificationCampaignRun { get; init; }
}
