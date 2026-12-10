using SATAxis.Application.Notifications;
using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessRemediationOperationalRow(
    Guid Id,
    string TaskNumber,
    string RemediationType,
    string Status,
    string RecommendedAction,
    Guid? CertificationCampaignId,
    string CampaignName,
    Guid? CertificationCampaignRunId,
    string RunNumber,
    Guid? CertificationItemId,
    Guid? AccessDeviationId,
    Guid? PersonId,
    string Person,
    Guid? AccountId,
    string Account,
    Guid? BusinessApplicationId,
    string Application,
    Guid? TechnicalRoleId,
    string Role,
    Guid? TechnicalPermissionId,
    string TechnicalPermission,
    string Severity,
    string Criticality,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DueDate,
    DateTimeOffset? ExecutedAt,
    DateTimeOffset? VerifiedAt,
    string ResultSummary,
    string EvidenceReference,
    string Comment,
    string ErrorMessage,
    bool IsAutomatic,
    bool IsDryRunOnly,
    int RequiredApprovalCount,
    int ApprovalCount,
    Guid? ResponsibleSysUserId,
    string ResponsibleSysUser,
    string EffectiveGovernancePolicyName,
    bool RequiresJustification,
    string Justification,
    bool RequiresEvidence,
    Guid? ExecutionQueueItemId,
    string ExecutionQueueStatus,
    int ExecutionProgressPercent,
    string ExecutionProgressMessage,
    string ExecutionErrorMessage,
    WorkerDispatchDecisionDto? WorkerDispatch,
    IReadOnlyList<AccessRemediationApprovalOperationalRow> Approvals,
    string? RetryBlockReason = null,
    bool CanObserve = false,
    AccessRemediationObservationSummary? Observation = null,
    string? QueueBlockReason = null,
    SapRoleRecoveryInfo? SapRecovery = null
)
{
    public byte[] RowVersion { get; init; } = [];
    public OperationReasonContext? OperationReasonContext { get; init; }
    public bool CanSupplyOperationReason { get; init; }
    public string? OperationReasonInitiator { get; init; }
    public string? OperationReasonAuthor { get; init; }
    public string? ResponsiblePersonName { get; init; }
    public string? ResponsibleAccountDisplayName { get; init; }
    public string OperationLabel => AccessTaskOperationLabels.Access(RemediationType);
    public bool CanDecideApproval { get; init; }
    public bool CanResolveManualFailure { get; init; }
    public NotificationContextDto? ChangeContext { get; init; }
    public ApprovalFlowDto? ApprovalFlow { get; init; }
    public IReadOnlyList<ApprovalCycleHistoryDto> PreviousApprovalCycles { get; init; } = [];
    public AccessRemediationActionCapabilitiesDto? ActionCapabilities { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public IReadOnlyList<AccessSynchronizationPrerequisiteDto> SynchronizationPrerequisites { get; init; } = [];
    public AdministrativeClosureInfo? AdministrativeClosure { get; init; }
}
