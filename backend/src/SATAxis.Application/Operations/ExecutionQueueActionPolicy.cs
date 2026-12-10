using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class ExecutionQueueActionPolicy
{
    public static ExecutionQueueActionCapabilitiesDto Evaluate(ExecutionQueueItemDto item, bool canManage,
        string? approvalBlockReason = null, string? resumeBlockReason = null, bool hasOtherProcessing = false, string? retryBlockReason = null)
    {
        if (string.IsNullOrWhiteSpace(approvalBlockReason)) approvalBlockReason = null;
        if (string.IsNullOrWhiteSpace(resumeBlockReason)) resumeBlockReason = null;
        if (string.IsNullOrWhiteSpace(retryBlockReason)) retryBlockReason = null;
        OperationActionCapabilityDto Action(bool candidate, string reason, string? block = null, bool showBlocked = false)
            => !canManage ? new(false, "No tenés permiso para operar la cola del Worker.")
                : !candidate ? new(false, reason)
                : !string.IsNullOrWhiteSpace(block) ? new(false, block, showBlocked)
                : new(true, "", true);
        if (item.RequestSource == ReportViewContracts.RequestSource)
        {
            var ephemeral = new OperationActionCapabilityDto(false, "La consulta es temporal. Solicite una nueva consulta.");
            return new(ephemeral, ephemeral, ephemeral,
                Action(item.Status is (ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Running
                    or ExecutionQueueStatuses.Paused or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Scheduled)
                    && !item.CancelRequested, "La consulta ya terminó o tiene una cancelación solicitada."), ephemeral);
        }
        var external = AccessRemediationExecutionPolicy.IsExternalPrerequisite(item.WaitingReasonCode);
        var operationalPause = item.PauseRequested && item.Status is (ExecutionQueueStatuses.Paused
            or ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Retry);
        var retryCandidate = item.Status == ExecutionQueueStatuses.Failed || item.Status == ExecutionQueueStatuses.Paused && external;
        var resumeBlock = approvalBlockReason ?? resumeBlockReason;
        var retryBlock = approvalBlockReason ?? (string.IsNullOrWhiteSpace(item.RetryBlockReason) ? retryBlockReason : item.RetryBlockReason);
        var completionOnly = ExecutionQueueCompletionCheckpoint.Contains(item.ResultJson);
        return new(
            Action(item.Status is (ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Retry)
                && !item.PauseRequested && !item.CancelRequested, "El trabajo no admite una nueva pausa operativa.",
                completionOnly ? "El ejecutor ya terminó; sólo queda completar su cierre." : null),
            Action(operationalPause && !external && !item.CancelRequested,
                approvalBlockReason ?? "El trabajo no tiene una pausa operativa para reanudar. El despacho de cambios se realiza desde su tarea gobernada.", resumeBlock),
            Action(retryCandidate && !item.CancelRequested, "El trabajo no está en un estado que admita reintento.",
                retryBlock, showBlocked: true),
            Action(item.Status is (ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Running
                    or ExecutionQueueStatuses.Paused or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Failed)
                && !item.CancelRequested, "El trabajo ya terminó o tiene una cancelación solicitada.", item.CancelBlockReason),
            Action(!completionOnly && !hasOtherProcessing && item.Status == ExecutionQueueStatuses.Failed && item.JobType == ExecutionQueueTypes.AccessRemediationExecution,
                "El trabajo no admite una consulta de acceso.", item.ObserveBlockReason, showBlocked: true));
    }
}
