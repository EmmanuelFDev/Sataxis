using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<(bool Blocked, bool Changed)> WaitForOriginIdentityResolutionsAsync(
        ExecutionQueueItem item, DateTimeOffset now, CancellationToken ct)
    {
        if (item.JobType != ExecutionQueueTypes.AccessRemediationExecution || !item.EntityId.HasValue)
            return (false, false);
        var task = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == item.EntityId && !x.IsDeleted, ct);
        if (task?.PersonId is not long personId || task.IsDryRunOnly
            || !task.TechnicalRoleId.HasValue && !task.TechnicalPermissionId.HasValue
                && task.RemediationType != "GovernedApplicationConnectorAccountRecipientSynchronization")
            return (false, false);

        // Las consultas de identidad de la misma operación y Persona son prerrequisitos
        // de sus efectos externos. Esperarlas no consume intentos ni amplía el alcance.
        var originIds = _db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.AccessRemediationTaskId == task.Id)
            .Select(x => x.ExecutionQueueItemId);
        if (item.ParentExecutionQueueItemId.HasValue && await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted && x.Id == item.ParentExecutionQueueItemId
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && x.EntityType == nameof(Person) && x.EntityId == personId
                && x.RequestSource == Operations.ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource
                && originIds.Contains(x.Id), ct))
            originIds = originIds.Where(x => x == item.ParentExecutionQueueItemId.Value);
        var identityTaskIds = from origin in _db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            join identityTask in _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                on origin.AccessRemediationTaskId equals identityTask.Id
            where !origin.IsDeleted && originIds.Contains(origin.ExecutionQueueItemId)
                && !identityTask.IsDeleted && identityTask.PersonId == personId && !identityTask.IsDryRunOnly
                && identityTask.RemediationType == "GovernedAccountResolveOrLink"
            select identityTask.Id;
        var dependency = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                && x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue
                && identityTaskIds.Contains(x.EntityId.Value) && UnfinishedQueueStatuses.Contains(x.Status))
            .OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        // Una resolución fallida no se reactiva ni se espera indefinidamente. La validación
        // autoritativa de ejecución seguirá bloqueando el paquete si falta una identidad.
        if (dependency is null) return (false, false);
        var message = $"En espera de la verificación de identidad {dependency.PublicId} requerida por esta operación antes de modificar accesos.";
        var changed = item.WaitingForExecutionQueueItemId != dependency.Id || item.ProgressMessage != message
            || item.WaitingReasonCode != ExecutionQueueWaitingReasonCodes.ExternalIdentityPending;
        if (changed)
        {
            item.WaitingForExecutionQueueItemId = dependency.Id;
            item.WaitingForResource = "identidades externas de la operación";
            item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ExternalIdentityPending;
            item.ProgressMessage = message;
            item.LastProgressAt = now;
            await AddLogAsync(item.Id, "Information", message, "{}", ct);
        }
        return (true, changed);
    }
}
