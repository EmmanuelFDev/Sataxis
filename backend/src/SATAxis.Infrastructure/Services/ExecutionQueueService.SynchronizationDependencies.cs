using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<(bool Blocked, bool Changed)> WaitForOriginSynchronizationsAsync(
        ExecutionQueueItem item, DateTimeOffset now, CancellationToken ct)
    {
        if (item.JobType != ExecutionQueueTypes.AccessRemediationExecution || !item.EntityId.HasValue)
            return (false, false);
        var task = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == item.EntityId && !x.IsDeleted, ct);
        if (task is null || !task.PersonId.HasValue || task.IsDryRunOnly
            || !task.TechnicalRoleId.HasValue && !task.TechnicalPermissionId.HasValue)
            return (false, false);
        var dependencies = await Operations.AccessSynchronizationDependencyQuery.ForTasksAsync(_db, [task.Id], ct);
        var synchronizationTasks = Operations.AccessSynchronizationDependencyQuery.ForExecution(
            dependencies.GetValueOrDefault(task.Id) ?? [], item.ParentExecutionQueueItemId);
        if (synchronizationTasks.Count == 0) return (false, false);
        var taskIds = synchronizationTasks.Select(x => x.InternalTaskId).ToArray();
        var pending = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                && x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue
                && taskIds.Contains(x.EntityId.Value) && UnfinishedQueueStatuses.Contains(x.Status))
            .OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (pending is not null)
        {
            var message = $"En espera de la consulta física {pending.PublicId} antes de modificar accesos del paquete.";
            var changed = item.WaitingForExecutionQueueItemId != pending.Id || item.ProgressMessage != message;
            if (changed)
            {
                item.WaitingForExecutionQueueItemId = pending.Id;
                item.WaitingForResource = "consultas físicas de la sincronización";
                item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ExternalObservationPending;
                item.ProgressMessage = message;
                item.LastProgressAt = now;
                await AddLogAsync(item.Id, "Information", message, "{}", ct);
            }
            return (true, changed);
        }
        if (synchronizationTasks.All(x => x.Status == AccessRemediationStatuses.Verified)) return (false, false);
        var failedSynchronizations = synchronizationTasks
            .Where(x => x.Status != AccessRemediationStatuses.Verified)
            .Select(x => new { taskId = x.TaskId, status = x.Status, message = x.Message })
            .ToArray();
        var cause = "La sincronización tiene consultas sin completar. No se modificaron accesos en este trabajo.";
        var evidence = AccessRetryEvidence.BeforeDispatch((item.Attempts, item.ResultJson), (task.ExecutedAt.HasValue ? 1 : 0, task.ResultSummary));
        var resultJson = JsonSerializer.Serialize(new
        {
            failureCode = AccessRemediationFailureCodes.ObservationFailed,
            externalMutationStarted = evidence.ExternalMutationStarted, retryEvidence = evidence,
            phase = "AntesDePlataforma", message = cause, previousResult = item.ResultJson,
            synchronizationTaskIds = failedSynchronizations.Select(x => x.taskId),
            failedSynchronizations
        });
        item.Status = ExecutionQueueStatuses.Failed;
        item.FinishedAt = now;
        item.LockedUntil = null;
        item.LockedByWorkerName = string.Empty;
        item.WaitingForExecutionQueueItemId = null;
        item.WaitingForResource = string.Empty;
        item.WaitingReasonCode = string.Empty;
        item.ErrorMessage = cause;
        item.ProgressMessage = cause;
        item.LastProgressAt = now;
        item.ResultJson = resultJson;
        task.Status = AccessRemediationStatuses.Failed;
        task.ErrorMessage = cause;
        task.ResultSummary = resultJson;
        await AddLogAsync(item.Id, "Error", cause, resultJson, ct);
        await UpdateAccessChangeSnapshotAsync(item.Id, SnapshotStatusForQueueStatus(item.Status), null, ct);
        return (true, true);
    }
}
