using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessDeviationResponse(
    Guid Id,
    string DeviationNumber,
    Guid? AccessReconciliationRunId,
    Guid? CertificationCampaignId,
    Guid? CertificationItemId,
    string DeviationType,
    string Status,
    string Severity,
    Guid? PersonId,
    Guid? AccountId,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? TechnicalRoleId,
    Guid? TechnicalPermissionId,
    Guid? AssignedSysUserId,
    DateTimeOffset? DueDate,
    string Description,
    string RecommendedAction,
    string ResolutionNotes,
    DateTimeOffset CreatedAt,
    Guid? CreatedBySysUserPublicId,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBySysUserPublicId,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBySysUserPublicId,
    bool IsDeleted,
    byte[] RowVersion,
    Guid? ConnectorId = null
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public Guid? CaseId { get; init; }
    public Guid? DetectionId { get; init; }
    public string CaseNumber { get; init; } = string.Empty;
    public string Category { get; init; } = "Other";
    public string? PersonLabel { get; init; }
    public string? AccountLabel { get; init; }
    public string? TechnicalPlatformLabel { get; init; }
    public string? ApplicationLabel { get; init; }
    public string? RoleLabel { get; init; }
    public string? PermissionLabel { get; init; }
    public string? AssignedSysUserLabel { get; init; }
    public DateTimeOffset? FirstDetectedAt { get; init; }
    public DateTimeOffset? LastDetectedAt { get; init; }
    public DateTimeOffset? DetectedAt { get; init; }
    public DateTimeOffset? EvidenceAt { get; init; }
    public DateTimeOffset? ResolvedAt { get; init; }
    public int DetectionCount { get; init; }
    public Guid? CertificationCampaignRunId { get; init; }
    public IReadOnlyList<AccessDeviationStateChange> StateHistory { get; init; } = [];
}
