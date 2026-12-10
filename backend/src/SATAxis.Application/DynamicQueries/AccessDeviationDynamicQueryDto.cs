namespace SATAxis.Application.DynamicQueries;

public sealed class AccessDeviationDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? AccessReconciliationRunId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? AssignedSysUserId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? CertificationCampaignId { get; init; }
    public Guid? CertificationItemId { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? TechnicalPermissionId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? TechnicalRoleId { get; init; }
    public string DeviationNumber { get; init; } = string.Empty;
    public string DeviationType { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset? DueDate { get; init; }
    public string RecommendedAction { get; init; } = string.Empty;
    public string ResolutionNotes { get; init; } = string.Empty;
}
