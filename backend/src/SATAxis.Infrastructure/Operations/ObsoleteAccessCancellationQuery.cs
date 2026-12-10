using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

// Sólo clasifica el resultado. No cancela, verifica ni vuelve a ejecutar accesos.
internal static class ObsoleteAccessCancellationQuery
{
    internal static async Task<IReadOnlyDictionary<long, NotificationAccessResolutionDto>> ReadAsync(
        SataxisDbContext db, long[] causeIds, IReadOnlyCollection<AccessRemediationTask> tasks,
        CancellationToken ct, DateTimeOffset? recordedAt = null)
    {
        var candidates = tasks.Where(task => !task.IsDeleted && task.Status == AccessRemediationStatuses.Cancelled
            && task.PersonId is > 0 && task.AccountId is > 0 && !task.IsDryRunOnly
            && (!recordedAt.HasValue || (task.UpdatedAt ?? task.CreatedAt) <= recordedAt)).ToArray();
        if (candidates.Length == 0 || causeIds.Length == 0) return new Dictionary<long, NotificationAccessResolutionDto>();
        var ids = candidates.Select(task => task.Id).ToArray();
        var origins = await db.Set<AccessRemediationTaskOrigin>().AsNoTracking()
            .Where(origin => !origin.IsDeleted && ids.Contains(origin.AccessRemediationTaskId)
                && causeIds.Contains(origin.ExecutionQueueItemId)).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<AccessRemediationTaskOrigin>()
                     .Where(entry => entry.State is EntityState.Added or EntityState.Modified))
            if (!entry.Entity.IsDeleted && ids.Contains(entry.Entity.AccessRemediationTaskId)
                && causeIds.Contains(entry.Entity.ExecutionQueueItemId)
                && !origins.Any(origin => origin.AccessRemediationTaskId == entry.Entity.AccessRemediationTaskId
                    && origin.ExecutionQueueItemId == entry.Entity.ExecutionQueueItemId)) origins.Add(entry.Entity);
        var causeTasks = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, causeIds)
            .IgnoreQueryFilters().AsNoTracking().ToListAsync(ct);
        foreach (var tracked in db.ChangeTracker.Entries<ExecutionQueueItem>()
                     .Where(entry => causeIds.Contains(entry.Entity.Id) && entry.State is EntityState.Added or EntityState.Modified))
        {
            causeTasks.RemoveAll(task => task.Id == tracked.Entity.Id);
            causeTasks.Add(tracked.Entity);
        }
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, causeTasks, ct);
        var executions = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue
                && ids.Contains(item.EntityId.Value)).ToListAsync(ct);
        foreach (var tracked in db.ChangeTracker.Entries<ExecutionQueueItem>()
                     .Where(entry => entry.Entity.EntityType == nameof(AccessRemediationTask)
                         && entry.Entity.EntityId.HasValue && ids.Contains(entry.Entity.EntityId.Value)
                         && entry.State is EntityState.Added or EntityState.Modified))
        {
            executions.RemoveAll(item => item.Id == tracked.Entity.Id);
            executions.Add(tracked.Entity);
        }
        var result = new Dictionary<long, NotificationAccessResolutionDto>();
        foreach (var task in candidates)
        {
            var work = executions.Where(item => item.EntityId == task.Id).ToArray();
            if (!HasSafeCancellation(task, work, recordedAt)) continue;
            foreach (var origin in origins.Where(origin => origin.AccessRemediationTaskId == task.Id))
            {
                if (recordedAt.HasValue && origin.CreatedAt > recordedAt) continue;
                var visited = new HashSet<long>();
                var id = origin.ExecutionQueueItemId;
                while (visited.Add(id) && ancestors.TryGetValue(id, out var cause))
                {
                    if (cause.CreatedAt > task.CreatedAt && IsOppositeCandidate(task, cause.ResultJson))
                    {
                        result[task.Id] = new(task.PublicId, task.RemediationType.EndsWith("Revoke", StringComparison.Ordinal)
                            ? "Se dejó sin efecto una revocación anterior porque el acceso volvió a ser necesario."
                            : "Se dejó sin efecto un otorgamiento anterior porque el acceso ya no era necesario.");
                        break;
                    }
                    if (!cause.ParentExecutionQueueItemId.HasValue) break;
                    id = cause.ParentExecutionQueueItemId.Value;
                }
                if (result.ContainsKey(task.Id)) break;
            }
        }
        return result;
    }

    internal static bool IsOppositeCandidate(AccessRemediationTask task, string checkpointJson)
    {
        PolicyAccessReconciliationCheckpoint? checkpoint;
        try { checkpoint = PolicyAccessReconciliationCheckpoint.Read(checkpointJson); }
        catch (InvalidOperationException) { return false; }
        if (task.PersonId is not > 0 || task.AccountId is not > 0 || checkpoint is null
            || !checkpoint.PersonScopes.TryGetValue(task.PersonId.Value, out var scope)
            || !scope.AllowsAccount(task.AccountId.Value)
            || task.TechnicalRoleId.HasValue == task.TechnicalPermissionId.HasValue) return false;
        var role = task.TechnicalRoleId.HasValue;
        var target = task.TechnicalRoleId ?? task.TechnicalPermissionId!.Value;
        var granted = role ? scope.GrantTechnicalRoleIds : scope.GrantTechnicalPermissionIds;
        var removed = role ? scope.RemovedTechnicalRoleIds : scope.RemovedTechnicalPermissionIds;
        return task.RemediationType.EndsWith("Revoke", StringComparison.Ordinal)
            ? granted?.Contains(target) == true && removed?.Contains(target) != true && !scope.ReconcileRemovedTargets
            : task.RemediationType.EndsWith("Grant", StringComparison.Ordinal)
                && removed?.Contains(target) == true && granted is not null && !granted.Contains(target);
    }

    internal static bool HasSafeCancellation(AccessRemediationTask task, IReadOnlyCollection<ExecutionQueueItem> work,
        DateTimeOffset? recordedAt)
    {
        if (task.Status != AccessRemediationStatuses.Cancelled
            || task.ExecutedAt.HasValue && !AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(task.ResultSummary)
            || AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(0, task.ResultSummary)) return false;
        return work.All(item => (item.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Completed)
                && item.FinishedAt.HasValue && (!recordedAt.HasValue || item.FinishedAt <= recordedAt)
                && !AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(item.Attempts, item.ResultJson))
            && (work.Count == 0 || work.Any(item => item.Status == ExecutionQueueStatuses.Cancelled
                && item.CancelRequestedAt.HasValue && (!recordedAt.HasValue || item.CancelRequestedAt <= recordedAt)));
    }
}
