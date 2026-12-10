using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task CancelUnstartedRemediationAsync(ExecutionQueueItem item, string reason, CancellationToken ct)
    {
        if (item.Attempts != 0 || item.JobType is not (ExecutionQueueTypes.AccessRemediationExecution
                or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)) return;
        var taskId = ResolveAccessRemediationTaskId(item);
        var task = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        if (task is null || task.Status is not (AccessRemediationStatuses.PendingExecution or AccessRemediationStatuses.Approved)
            || task.ExecutedAt.HasValue || task.VerifiedAt.HasValue) return;
        // Cancelar un envío histórico no puede cancelar una operación que tiene otro envío activo.
        if (await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.Id != item.Id && x.EntityId == task.Id
            && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution || x.JobType == ExecutionQueueTypes.GrantPermission
                || x.JobType == ExecutionQueueTypes.RevokePermission)
            && (x.Id > item.Id || UnfinishedQueueStatuses.Contains(x.Status)), ct)) return;
        task.Status = AccessRemediationStatuses.Cancelled;
        task.UpdatedAt = DateTimeOffset.UtcNow;
        if (_audit is not null)
            await _audit.WriteAsync("RemediationCancelled", nameof(AccessRemediationTask), task.PublicId,
                newValues: new { task.Status, queueItemId = item.PublicId, externalExecutionStarted = false },
                justification: Normalize(reason, "Cancelado desde UI"), cancellationToken: ct);
    }

    private async Task<bool> TryReconcileAccessRemediationCancellationAsync(
        ExecutionQueueItem item, CancellationToken cancellationToken)
    {
        if (item.Status != ExecutionQueueStatuses.Cancelled
            || item.JobType is not (ExecutionQueueTypes.AccessRemediationExecution
                or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
            || AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(item.Attempts, item.ResultJson))
            return false;

        var taskId = ResolveAccessRemediationTaskId(item);
        if (taskId <= 0) return false;
        // Una cancelación histórica nunca reemplaza una ejecución posterior o todavía activa.
        if (await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().AnyAsync(x =>
                !x.IsDeleted && x.Id != item.Id && x.EntityType == nameof(AccessRemediationTask)
                && x.EntityId == taskId
                && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || x.JobType == ExecutionQueueTypes.GrantPermission || x.JobType == ExecutionQueueTypes.RevokePermission)
                && (x.Id > item.Id || UnfinishedQueueStatuses.Contains(x.Status)), cancellationToken))
            return false;

        var task = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, cancellationToken);
        if (task is null || task.Status is not (AccessRemediationStatuses.Approved
                or AccessRemediationStatuses.PendingExecution or AccessRemediationStatuses.Running or AccessRemediationStatuses.Failed)
            || task.ExecutedAt.HasValue && !AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(task.ResultSummary)
            || task.VerifiedAt.HasValue
            || AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(item.Attempts, task.ResultSummary))
            return false;

        // Cola y tarea se guardan juntas con sus RowVersion. Se conserva toda evidencia previa;
        // cancelar no remedia el hallazgo ni concede autoridad para volver a escribir.
        task.Status = AccessRemediationStatuses.Cancelled;
        await AddLogAsync(item.Id, "Warning", "Tarea de remediación cancelada sin efectos externos; el hallazgo permanece sin resolver.",
            item.CancelReason, cancellationToken);
        return true;
    }
}
