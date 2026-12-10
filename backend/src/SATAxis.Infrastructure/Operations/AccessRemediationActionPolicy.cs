using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessRemediationActionPolicy
{
    internal static AccessRemediationActionCapabilitiesDto Evaluate(AccessRemediationOperationalRow row,
        GovernedOperationPermissions permissions, string? manualBlockReason = null, bool hasProcessing = false,
        bool hasExecutionHistory = false, string? observationBlockReason = null, string? recoveryBlockReason = null)
    {
        var activeExecution = Active(row.ExecutionQueueStatus);
        var activeObservation = Active(row.Observation?.Status);
        var processing = hasProcessing || activeExecution || activeObservation;
        var activeReason = activeObservation ? "La operación tiene una observación activa en el Worker."
            : "La operación tiene un trabajo activo en el Worker.";
        var approved = row.ApprovalCount >= row.RequiredApprovalCount;
        OperationActionCapabilityDto Action(bool permission, bool candidate, string reason, string? block = null, bool showBlocked = false)
            => !permission ? new(false, "No tenés permiso para realizar esta acción.")
                : processing ? new(false, activeReason)
                : !candidate ? new(false, reason)
                : !string.IsNullOrWhiteSpace(block) ? new(false, block, showBlocked)
                : new(true, "", true);
        var pending = row.Status is AccessRemediationStatuses.Created or AccessRemediationStatuses.PendingApproval;
        var manualDispatch = row.WorkerDispatch?.Mode.Equals(WorkerDispatchModes.AutomaticAfterApproval, StringComparison.OrdinalIgnoreCase) != true;
        var dispatch = row.Status == AccessRemediationStatuses.Failed || manualDispatch || row.WorkerDispatch?.CanRetry == true;
        var automaticSimulation = !manualDispatch && row.Status != AccessRemediationStatuses.Failed && row.IsDryRunOnly;
        var queueCandidate = row.IsAutomatic && approved && dispatch && row.Status is (AccessRemediationStatuses.Approved
            or AccessRemediationStatuses.PendingExecution or AccessRemediationStatuses.Failed);
        var queue = Action(permissions.CanQueueAccess(row.Status, manualDispatch), queueCandidate,
            !approved ? "La operación todavía requiere aprobaciones." : "La operación no admite despacho al Worker en su estado y modalidad actuales.",
            automaticSimulation ? "La tarea es una simulación y no admite reintentar el despacho automático."
                : row.QueueBlockReason ?? row.RetryBlockReason, showBlocked: true);
        var bulk = queue.Allowed && row.RequiresJustification && string.IsNullOrWhiteSpace(row.Justification)
            ? new OperationActionCapabilityDto(false, "Requiere justificación para ser encolada.") : queue;
        return new(
            Action(permissions.ExecuteAccess, row.Status is (AccessRemediationStatuses.Created or AccessRemediationStatuses.PendingApproval or AccessRemediationStatuses.Approved),
                "La operación no admite asignación de responsable en su estado actual."),
            Action(true, pending && row.CanDecideApproval && !approved, "No estás habilitado para aprobar el nivel pendiente de esta operación."),
            Action(true, pending && row.CanDecideApproval, "No estás habilitado para rechazar el nivel pendiente de esta operación."),
            Action(permissions.VerifyAccess, row.Status is (AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Cancelled),
                "Sólo pueden reabrirse operaciones rechazadas o canceladas."),
            Action(permissions.ExecuteAccess, !hasExecutionHistory && row.Status == AccessRemediationStatuses.Created && row.ExecutedAt is null && row.VerifiedAt is null
                && row.RemediationType is ("GovernedPermissionGrant" or "GovernedPermissionRevoke" or "GovernedRoleGrant" or "GovernedRoleRevoke")
                && row.TechnicalPermissionId.HasValue != row.TechnicalRoleId.HasValue, "La operación no admite recálculo en su estado actual."),
            Action(permissions.VerifyAccess, !row.IsAutomatic && approved
                && (row.Status is (AccessRemediationStatuses.Approved or AccessRemediationStatuses.PendingExecution)
                    || row.Status == AccessRemediationStatuses.Created && row.RequiredApprovalCount == 0),
                "La ejecución manual requiere una operación manual con las aprobaciones exigidas.", manualBlockReason, showBlocked: true),
            Action(permissions.RequestException, row.Status is (AccessRemediationStatuses.Created or AccessRemediationStatuses.PendingApproval
                or AccessRemediationStatuses.Approved or AccessRemediationStatuses.Failed) && (row.CertificationItemId.HasValue || row.AccessDeviationId.HasValue)
                && !(row.Status == AccessRemediationStatuses.Failed && row.ExecutedAt.HasValue),
                "La operación no tiene un origen o estado que admita solicitar una excepción."),
            Action(permissions.VerifyAccess, row.Status == AccessRemediationStatuses.VerificationPending, "La operación no está pendiente de verificación."),
            Action(permissions.ExecuteAccess, row.CanObserve, "La operación no admite una observación en su estado actual.", observationBlockReason),
            Action(permissions.ExecuteAccess, row.Status == AccessRemediationStatuses.Failed && !row.IsDryRunOnly
                && row.SapRecovery is { ResolvedAt: null }, "La operación no tiene un resultado SAP pendiente de resolver.",
                observationBlockReason ?? recoveryBlockReason),
            queue, bulk);
    }

    private static bool Active(string? status) => status is ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled
        or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused;
}
