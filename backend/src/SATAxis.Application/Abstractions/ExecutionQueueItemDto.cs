using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using System.Text.Json.Serialization;
using SATAxis.Application.Operations;
using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueItemDto(
    [property: JsonIgnore] long Id,
    [property: JsonIgnore] Guid PublicId,
    string QueueName,
    string JobType,
    string OperationType,
    int OperationVersion,
    string Status,
    string Priority,
    int PriorityWeight,
    [property: JsonIgnore] string PayloadJson,
    string RequestSource,
    string EntityType,
    [property: JsonIgnore] long? EntityId,
    long? EntitySequence,
    [property: JsonIgnore] long? PredecessorExecutionQueueItemId,
    [property: JsonIgnore] long? ParentExecutionQueueItemId,
    string CorrelationId,
    DateTimeOffset AvailableAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    DateTimeOffset? LockedUntil,
    string LockedByWorkerName,
    int Attempts,
    int MaxAttempts,
    DateTimeOffset? LastHeartbeatAt,
    int ProgressPercent,
    long ProgressCurrent,
    long ProgressTotal,
    [property: JsonIgnore] string ProgressMessage,
    [property: JsonIgnore] long? WaitingForExecutionQueueItemId,
    [property: JsonIgnore] string WaitingForResource,
    string WaitingReasonCode,
    DateTimeOffset? LastProgressAt,
    bool PauseRequested,
    DateTimeOffset? PausedAt,
    string PauseReason,
    bool CancelRequested,
    DateTimeOffset? CancelRequestedAt,
    string CancelReason,
    [property: JsonIgnore] string ResultJson,
    [property: JsonIgnore] string ErrorMessage
)
{
    public NotificationContextDto? ChangeContext { get; init; }
    public ExecutionQueueTaskReferenceDto? OperationalTask { get; init; }
    public ExecutionQueueTaskReferenceDto? PredecessorOperationalTask { get; init; }
    public ExecutionQueueTaskReferenceDto? BlockingOperationalTask { get; init; }
    public IReadOnlyList<AccessSynchronizationPrerequisiteDto> SynchronizationPrerequisites { get; init; } = [];
    public string? OperationLabel { get; init; } =
        ExecutionQueueOperationLabels.Resolve(JobType, OperationType, EntityType, PayloadJson);
    public ExecutionQueueActionCapabilitiesDto? ActionCapabilities { get; init; }
    public string RowVersion { get; init; } = string.Empty;
    public OperationalRecoveryInfo? OperationalRecovery { get; init; }
    public AdministrativeClosureInfo? AdministrativeClosure { get; init; }
    public string AdministrativeClosureScopeVersion { get; init; } = "";
    public ExternalOutcomeRecoveryInfo? ExternalOutcomeRecovery { get; init; }

    [JsonPropertyName("id")]
    public Guid PublicIdentifier => PublicId;

    [JsonPropertyName("payloadJson")]
    public string PublicPayloadJson => !HasPrivateContent && ListResultJson is null
        ? ExecutionQueuePublicSerialization.SanitizeJson(PayloadJson) : "{}";

    [JsonPropertyName("progressMessage")]
    public string PublicProgressMessage => ExecutionQueuePublicSerialization.SanitizeText(ProgressMessage);

    [JsonPropertyName("waitingForResource")]
    public string PublicWaitingForResource => ExecutionQueuePublicSerialization.SanitizeText(WaitingForResource);

    [JsonPropertyName("resultJson")]
    public string PublicResultJson => HasPrivateContent
        ? "{}" : ExecutionQueuePublicSerialization.SanitizeJson(ListResultJson ?? ResultJson);

    private bool HasPrivateContent => RequestSource == ReportViewContracts.RequestSource
        || JobType == ExecutionQueueTypes.ConnectorRead && AccountDiscoveryPreviewQueue.Matches(PayloadJson);

    [JsonIgnore]
    public string? ListResultJson { get; init; }

    [JsonPropertyName("errorMessage")]
    public string PublicErrorMessage => ExecutionQueuePublicSerialization.SanitizeText(ErrorMessage);

    [JsonIgnore]
    public string? RelatedTaskRemediationType { get; init; }

    [JsonIgnore]
    public string? RelatedTaskRetryBlockReason { get; init; }

    [JsonIgnore]
    public string? RelatedTaskCancelBlockReason { get; init; }

    [JsonIgnore]
    public string? RelatedTaskObserveBlockReason { get; init; }

    public Guid? WaitingForExecutionQueueItemPublicId { get; init; }

    public Guid? PredecessorExecutionQueueItemPublicId { get; init; }

    public ExecutionQueueResourceReferenceDto? WaitingResourceReference { get; init; }

    public IReadOnlyList<ExecutionQueueBlockerReferenceDto> BlockingChain { get; init; }
        = Array.Empty<ExecutionQueueBlockerReferenceDto>();

    public string BlockingChainWarning { get; init; } = string.Empty;

    public ExecutionQueueChildSummaryDto? ChildSummary { get; init; }

    public ExecutionQueueOverallSummaryDto OverallSummary => ExecutionQueueOverallSummaryFactory.Create(
        Status,
        ProgressPercent,
        ProgressCurrent,
        ProgressTotal,
        ProgressMessage,
        ChildSummary);

    public int DirectDependentCount { get; init; }

    public string? CancelBlockReason => OperationalRecovery is not null ? "La propuesta fue retirada para recuperar la operabilidad. Su resultado histórico se conserva."
        : ExternalOutcomeRecovery is not null ? "La reserva externa ya fue resuelta. Se conserva este intento histórico; cualquier cambio requiere una operación gobernada nueva."
        : ExecutionQueueCompletionCheckpoint.Contains(ResultJson) ? "El resultado ya está registrado; complete el cierre pendiente."
        : Status == ExecutionQueueStatuses.Running ? null
        : JobType == "CertificationCampaign.Execute" && Attempts > 0
            && Status is (ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused)
            ? "La certificación ya inició su ejecución. Reanude el trabajo para solicitar su cancelación durante la ejecución."
        : ChildSummary is { } children && children.Pending + children.Running + children.Paused > 0
            ? "El trabajo conserva hijos activos. Finalice o cancele primero sus ejecuciones."
            : AccessRemediationExecutionPolicy.GetCancelBlockReason(JobType, Status, Attempts, ResultJson) ?? RelatedTaskCancelBlockReason;

    public string? RetryBlockReason => OperationalRecovery is not null ? "Esta propuesta fue retirada para recuperar la operabilidad. Cree un cambio nuevo sobre el estado vigente."
        : ExternalOutcomeRecovery is not null ? "La reserva externa ya fue resuelta. Cree una operación gobernada nueva sobre el modelo vigente; este intento fallido no se repite."
        : ExecutionQueueCompletionCheckpoint.Contains(ResultJson)
            ? ExecutionQueueCompletionCheckpoint.Read(ResultJson, PublicId, JobType, EntityType, EntityId, PayloadJson) is null
                ? ExecutionQueueCompletionCheckpoint.InvalidScopeMessage : RelatedTaskRetryBlockReason
        : AccessRemediationExecutionPolicy.GetRetryBlockReason(
        JobType, Status, Attempts, WaitingReasonCode, ResultJson, RelatedTaskRemediationType) ?? RelatedTaskRetryBlockReason;

    public string? ObserveBlockReason => RelatedTaskObserveBlockReason;
}
