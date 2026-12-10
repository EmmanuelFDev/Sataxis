namespace SATAxis.Application.DynamicQueries;

public sealed class AccessRemediationTaskDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? AccessDeviationId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? CertificationCampaignId { get; init; }
    public Guid? CertificationItemId { get; init; }
    public Guid? ConnectorId { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? ResponsibleSysUserId { get; init; }
    public Guid? TechnicalPermissionId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? TechnicalRoleId { get; init; }
    public Guid? VerifierSysUserId { get; init; }
    public string TaskNumber { get; init; } = string.Empty;
    public string RemediationType { get; init; } = string.Empty;
    public string RecommendedAction { get; init; } = string.Empty;
    public string Justification { get; init; } = string.Empty;
    public string Comment { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset? DueDate { get; init; }
    public DateTimeOffset? ExecutedAt { get; init; }
    public DateTimeOffset? VerifiedAt { get; init; }
    public bool IsAutomatic { get; init; }
    public bool IsDryRunOnly { get; init; }
    public bool RequiresJustification { get; init; }
    public bool RequiresEvidence { get; init; }
    public int RequiredApprovalCount { get; init; }
    public int ApprovalCount { get; init; }
    public string EffectiveGovernancePolicyName { get; init; } = string.Empty;
    public string EffectiveOperationHash { get; init; } = string.Empty;
    public string EvidenceReference { get; init; } = string.Empty;
    public string ResultSummary { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
}
