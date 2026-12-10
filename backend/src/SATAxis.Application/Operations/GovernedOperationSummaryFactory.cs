using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class GovernedOperationSummaryFactory
{
    public static GovernedOperationSummaryDto Create(
        ExecutionQueueItem item,
        Guid? entityPublicId,
        Guid? predecessorPublicId,
        WorkerDispatchDecisionDto? workerDispatch,
        GovernedOperationChildSummaryDto childSummary,
        IReadOnlyCollection<string>? childStatuses = null,
        bool hasUnresolvedChildProposal = false
    )
    {
        var isPending = IsPendingStatus(item.Status);
        var isTerminal = IsTerminalStatus(item.Status);
        var applied = item.Status == ExecutionQueueStatuses.Completed;
        var organizational = PersonOrganizationalOperationPresentation.IsOperation(item.EntityType, item.JobType);
        var actionLabel = organizational
            ? PersonOrganizationalOperationPresentation.ActionLabel(item)
            : AccessTaskOperationLabels.CompoundActionFromPayload(item.JobType, item.OperationType, item.EntityType, item.PayloadJson);
        var presentationState = applied && organizational
            ? PersonOrganizationalOperationPresentation.AppliedState(childSummary, childStatuses)
            : ResolvePresentationState(item, workerDispatch, childSummary);
        var summary = new GovernedOperationSummaryDto(
            item.PublicId,
            item.EntityType,
            entityPublicId,
            item.OperationType,
            item.JobType,
            item.Status,
            presentationState,
            organizational ? PersonOrganizationalOperationPresentation.Summary(item, presentationState)
                : ResolveSummary(item.OperationType, presentationState, actionLabel),
            item.EntitySequence,
            predecessorPublicId,
            item.WaitingReasonCode,
            item.CreatedAt,
            item.AvailableAt,
            item.StartedAt,
            item.FinishedAt,
            isPending,
            isTerminal,
            applied,
            applied ? "Applied" : isPending ? "Pending" : "Unchanged",
            ExecutionQueuePublicSerialization.SanitizeText(item.ErrorMessage),
            workerDispatch,
            childSummary
        )
        {
            OperationLabel = AccessTaskOperationLabels.ModelFromPayload(item.JobType, item.OperationType, item.EntityType, item.PayloadJson),
            ActionLabel = actionLabel,
            OperationalRecovery = item.WaitingReasonCode == OperationalRecoveryMetadata.WaitingReasonCode
                ? OperationalRecoveryMetadata.Read(item.ResultJson, item.PublicId) : null
        };
        if (summary.OperationalRecovery is not null)
        {
            var derivedWorkRunning = childStatuses?.Any(IsPendingStatus) ?? childSummary.Active > 0;
            var hasOpenFailure = item.Status == ExecutionQueueStatuses.Failed || childSummary.Failed > 0 || childSummary.Rejected > 0;
            return summary with
            {
                PresentationState = derivedWorkRunning
                    ? "DerivedWorkRunning"
                    : childSummary.VerificationPending > 0
                        ? "PendingVerification"
                        : hasOpenFailure
                            ? "RequiresAttention"
                            : "Recovered",
                Summary = derivedWorkRunning
                    ? "Hay trabajos derivados en curso o pendientes. Se conservan los fallos anteriores y su evidencia."
                    : childSummary.VerificationPending > 0
                        ? "Los trabajos derivados finalizaron y queda pendiente verificar su resultado."
                        : hasOpenFailure
                            ? "Se permiten nuevos cambios. Hay fallos pendientes de seguimiento; se conservan el historial y la evidencia."
                            : "Operabilidad recuperada. Se conservaron el historial y la evidencia; la recuperación no confirmó el resultado externo."
            };
        }
        return GovernedOperationPresentation.RequiresResolution(summary)
            ? summary with { PresentationState = "RequiresAttention", Summary = "La propuesta falló y requiere resolución para desbloquear el modelo." }
            : hasUnresolvedChildProposal && !isPending
                ? summary with { PresentationState = "RequiresAttention", Summary = applied
                    ? "El cambio del modelo se aplicó, hay propuestas derivadas que requieren resolución."
                    : "Quedan propuestas derivadas fallidas que requieren resolución." }
            : childSummary.VerificationPending > 0 && !isPending
                ? summary with { PresentationState = childSummary.Failed > 0 ? "RequiresAttention" : "PendingVerification", Summary = organizational
                    ? PersonOrganizationalOperationPresentation.Summary(item, "PendingVerification")
                    : applied
                    ? "El cambio del modelo se aplicó; queda pendiente verificar los accesos derivados."
                    : "Queda pendiente verificar el resultado de los trabajos derivados de la operación." }
                : summary;
    }

    public static bool ShouldExpose(GovernedOperationSummaryDto summary)
        => summary.AdministrativeClosure is not null ? false : summary.OperationalRecovery is not null
            ? summary.PresentationState is "DerivedWorkRunning" or "PendingVerification" or "RequiresAttention"
            : summary.IsPending
           || summary.ChildSummary.Active > 0
           || summary.ChildSummary.VerificationPending > 0
           || summary.PresentationState == "RequiresAttention"
           || GovernedOperationPresentation.RequiresResolution(summary)
           || GovernedOperationPresentation.BlocksTechnicalModel(summary);

    public static bool IsPendingStatus(string? status)
        => status is ExecutionQueueStatuses.Paused
            or ExecutionQueueStatuses.Scheduled
            or ExecutionQueueStatuses.Queued
            or ExecutionQueueStatuses.Retry
            or ExecutionQueueStatuses.Running;

    public static string FinalOutcome(GovernedOperationSummaryDto summary, IReadOnlyCollection<string>? currentChildOutcomes = null) =>
        summary.Status == ExecutionQueueStatuses.Failed || (currentChildOutcomes?.Contains(ExecutionQueueStatuses.Failed) ?? summary.ChildSummary.Failed > 0) ? ExecutionQueueStatuses.Failed
        : summary.Status == ExecutionQueueStatuses.Rejected || (currentChildOutcomes?.Contains(ExecutionQueueStatuses.Rejected) ?? summary.ChildSummary.Rejected > 0) ? ExecutionQueueStatuses.Rejected
        : summary.Status == ExecutionQueueStatuses.Cancelled || (currentChildOutcomes?.Contains(ExecutionQueueStatuses.Cancelled) ?? summary.ChildSummary.Cancelled > 0) ? ExecutionQueueStatuses.Cancelled
        : ExecutionQueueStatuses.Completed;

    public static bool IsTerminalStatus(string? status)
        => status is ExecutionQueueStatuses.Completed
            or ExecutionQueueStatuses.Failed
            or ExecutionQueueStatuses.Cancelled
            or ExecutionQueueStatuses.Rejected;

    private static string ResolvePresentationState(
        ExecutionQueueItem item,
        WorkerDispatchDecisionDto? workerDispatch,
        GovernedOperationChildSummaryDto childSummary
    )
    {
        if (item.Status == ExecutionQueueStatuses.Completed)
        {
            return childSummary.Active > 0 || childSummary.Failed > 0 || childSummary.Rejected > 0 || childSummary.Cancelled > 0
                ? "AppliedWithChildren"
                : "Applied";
        }
        if (item.Status == ExecutionQueueStatuses.Failed) return "Failed";
        if (item.Status == ExecutionQueueStatuses.Cancelled) return "Cancelled";
        if (item.Status == ExecutionQueueStatuses.Rejected) return "Rejected";
        if (item.Status == ExecutionQueueStatuses.Running) return "Running";
        if (item.Status == ExecutionQueueStatuses.Retry) return "Retry";
        if (item.Status == ExecutionQueueStatuses.Scheduled) return "Scheduled";
        if (item.WaitingForExecutionQueueItemId.HasValue
            || item.WaitingReasonCode == ExecutionQueueWaitingReasonCodes.PredecessorPending
            || item.WaitingReasonCode == ExecutionQueueWaitingReasonCodes.ParentExecutionPending
            || item.WaitingReasonCode == ExecutionQueueWaitingReasonCodes.ModelDependencyPending)
        {
            return "WaitingPredecessor";
        }
        if (!string.IsNullOrWhiteSpace(item.WaitingReasonCode)
            || !string.IsNullOrWhiteSpace(item.WaitingForResource))
        {
            return "WaitingResource";
        }
        if (workerDispatch?.Status == WorkerDispatchStatuses.PendingApproval) return "PendingApproval";
        if (workerDispatch?.Status == WorkerDispatchStatuses.DispatchFailed) return "DispatchFailed";
        if (workerDispatch?.Status == WorkerDispatchStatuses.Blocked) return "WaitingResource";
        if (workerDispatch?.Status == WorkerDispatchStatuses.WaitingManual
            || item.Status == ExecutionQueueStatuses.Paused)
        {
            return "WaitingManual";
        }
        return "Queued";
    }

    private static string ResolveSummary(string operationType, string presentationState, string? actionLabel = null)
    {
        var operation = actionLabel ?? (operationType switch
        {
            ExecutionOperationTypes.Create => "Creación",
            ExecutionOperationTypes.UpdateAttributes => "Edición",
            ExecutionOperationTypes.Activate => "Activación",
            ExecutionOperationTypes.Deactivate => "Desactivación",
            ExecutionOperationTypes.Delete => "Eliminación",
            ExecutionOperationTypes.Grant => "Concesión",
            ExecutionOperationTypes.Revoke => "Revocación",
            ExecutionOperationTypes.ExtendValidity => "Prórroga",
            ExecutionOperationTypes.Reconcile => "Reconciliación",
            ExecutionOperationTypes.ChangeTechnicalComposition => "Cambio de composición técnica",
            _ => "Cambio gobernado"
        });
        var state = presentationState switch
        {
            "PendingApproval" => "pendiente de aprobación",
            "WaitingManual" => "en espera de despacho manual",
            "DispatchFailed" => "con fallo de despacho al Worker",
            "Scheduled" => "programado",
            "Queued" => "en cola",
            "WaitingPredecessor" => "en espera de una tarea anterior",
            "WaitingResource" => "en espera de un recurso",
            "Running" => "en ejecución",
            "Retry" => "pendiente de reintento",
            "Applied" => "aplicada",
            "AppliedWithChildren" => "aplicada con reconciliación posterior",
            "Failed" => "fallida",
            "Cancelled" => "cancelada",
            "Rejected" => "rechazada",
            _ => "pendiente"
        };
        return $"{operation} {state}.";
    }
}
