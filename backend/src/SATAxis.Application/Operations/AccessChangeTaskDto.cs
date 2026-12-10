using SATAxis.Application.Notifications;
using System.Text.Json.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessChangeTaskDto(
    Guid Id,
    string JobType,
    string OperationType,
    string Status,
    string EntityType,
    long? EntitySequence,
    Guid? PredecessorExecutionQueueItemId,
    Guid? WaitingForExecutionQueueItemId,
    string WaitingForResource,
    string WaitingReasonCode,
    string Summary,
    string PayloadJson,
    DateTimeOffset AvailableAt,
    DateTimeOffset CreatedAt,
    int ProgressPercent,
    long ProgressCurrent,
    long ProgressTotal,
    string ErrorMessage,
    string CorrelationId,
    string ResultJson,
    AccessChangeSnapshotDto? Snapshot = null,
    WorkerDispatchDecisionDto? WorkerDispatch = null,
    AccessChangeTaskDecisionCapabilityDto? DecisionCapability = null,
    ExecutionQueueResourceReferenceDto? WaitingResourceReference = null
)
{
    public NotificationContextDto? ChangeContext { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ApplicationStatus { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ApplicationRowVersion { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ApprovalStatus { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Executor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? WorkerJobId { get; init; }
    public ExecutionQueueTaskReferenceDto? BlockingOperationalTask { get; init; }
    public IReadOnlyList<NotificationResourceLinkDto> Resources { get; init; } = [];

    private string PresentationEntityType => EntityType == nameof(CertificationItem) ? EntityType : GovernanceEntityType ?? EntityType;
    public string OperationLabel => BusinessOperationLabel ?? AccessTaskOperationLabels.ModelFromPayload(JobType, OperationType, PresentationEntityType, PayloadJson);
    public string? ActionLabel => AccessTaskOperationLabels.CompoundActionFromPayload(JobType, OperationType, PresentationEntityType, PayloadJson);
    public string DisplayTitle => AccessTaskOperationLabels.ModelTaskDisplayTitleFromPayload(
        JobType, OperationType, PresentationEntityType, PayloadJson, OperationLabel);

    [JsonIgnore]
    public string? BusinessOperationLabel { get; init; }

    [JsonIgnore]
    public string? GovernanceEntityType { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }

    [JsonIgnore]
    public long InternalId { get; init; }
    public IReadOnlyList<ModelChangeApprovalRequirementDto> ApprovalRequirements { get; init; } = [];
    public IReadOnlyList<ApprovalCycleHistoryDto> PreviousApprovalCycles { get; init; } = [];
    public ExecutionQueueChildSummaryDto? ChildSummary { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
