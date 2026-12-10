using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

/// <summary>Recupera la continuidad operativa por expediente, sin mover la evidencia de origen.</summary>
internal static class AccessDeviationRemediationQuery
{
    internal static IQueryable<AccessRemediationTask> Related(SataxisDbContext db, AccessDeviation? deviation, long? itemId)
    {
        var id = deviation?.Id;
        var origins = Origins(db, id, deviation?.AccessDeviationCaseId);
        return db.AccessRemediationTasks.IgnoreQueryFilters().Where(t => !t.IsDeleted
            && (itemId.HasValue && t.CertificationItemId == itemId
                || origins.Any(d => t.AccessDeviationId == d.Id
                    || d.CertificationItemId.HasValue && t.CertificationItemId == d.CertificationItemId)));
    }

    private static IQueryable<AccessDeviation> Origins(SataxisDbContext db, long? deviationId, long? caseId)
        => db.AccessDeviations.IgnoreQueryFilters().Where(d => !d.IsDeleted
            && (d.Id == deviationId || caseId.HasValue && d.AccessDeviationCaseId == caseId));

    internal static async Task<(AccessRemediationTask? Task, bool BlocksDecision)> ReadAsync(
        SataxisDbContext db, AccessDeviation? deviation, long? itemId, CancellationToken ct,
        bool includePendingChanges = false)
    {
        var related = Related(db, deviation, itemId);
        if (includePendingChanges) related = related.AsNoTracking();
        var tasks = await related.OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id).ToListAsync(ct);
        if (includePendingChanges)
        {
            var entries = db.ChangeTracker.Entries<AccessRemediationTask>().ToArray();
            var modified = entries.Where(e => e.State is EntityState.Modified or EntityState.Deleted)
                .ToDictionary(e => e.Entity.Id);
            for (var index = 0; index < tasks.Count; index++)
                if (modified.TryGetValue(tasks[index].Id, out var entry)) tasks[index] = entry.Entity;
            tasks.RemoveAll(t => t.IsDeleted || modified.TryGetValue(t.Id, out var removed) && removed.State == EntityState.Deleted);
            var added = entries
                .Where(e => e.State == EntityState.Added && !e.Entity.IsDeleted).Select(e => e.Entity).ToArray();
            if (added.Length > 0)
            {
                var origins = await Origins(db, deviation?.Id, deviation?.AccessDeviationCaseId)
                    .Select(d => new { d.Id, d.CertificationItemId }).ToArrayAsync(ct);
                tasks.InsertRange(0, added.Where(t => itemId.HasValue && t.CertificationItemId == itemId
                    || origins.Any(d => t.AccessDeviationId == d.Id
                        || d.CertificationItemId.HasValue && t.CertificationItemId == d.CertificationItemId)));
            }
        }
        if (tasks.Count == 0) return (null, false);
        var ids = tasks.Where(t => t.Id > 0).Select(t => t.Id).ToArray();
        // No retener bloqueos operativos durante una decisión de negocio.
        var active = await ExecutionQueueDependencyQuery.ReadCommittedForEntities(db, nameof(AccessRemediationTask), ids)
            .AsNoTracking().Where(q => !q.IsDeleted
                && (q.Status == ExecutionQueueStatuses.Queued || q.Status == ExecutionQueueStatuses.Scheduled
                    || q.Status == ExecutionQueueStatuses.Running || q.Status == ExecutionQueueStatuses.Retry
                    || q.Status == ExecutionQueueStatuses.Paused))
            .Select(q => new { q.Id, TaskId = q.EntityId!.Value }).ToListAsync(ct);
        var activeTasks = active.Select(q => q.TaskId).ToHashSet();
        if (includePendingChanges)
        {
            var changed = db.ChangeTracker.Entries<ExecutionQueueItem>()
                .Where(e => e.Entity.EntityType == nameof(AccessRemediationTask) && e.Entity.EntityId is long id && ids.Contains(id)
                    && (e.State == EntityState.Added || e.State == EntityState.Modified && e.Property(q => q.Status).IsModified))
                .Select(e => e.Entity).ToArray();
            var changedIds = changed.Select(q => q.Id).ToHashSet();
            activeTasks = active.Where(q => !changedIds.Contains(q.Id)).Select(q => q.TaskId).ToHashSet();
            activeTasks.UnionWith(changed.Where(q => !q.IsDeleted && q.Status is (ExecutionQueueStatuses.Queued
                or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry
                or ExecutionQueueStatuses.Paused)).Select(q => q.EntityId!.Value));
        }
        var attempts = await db.SapRoleWriteAttempts.AsNoTracking().IgnoreQueryFilters()
            .Where(a => !a.IsDeleted && ids.Contains(a.AccessRemediationTaskId)).ToListAsync(ct);
        foreach (var task in tasks)
        {
            var writes = attempts.Where(a => a.AccessRemediationTaskId == task.Id).ToArray();
            var unresolved = task.Status != AccessRemediationStatuses.Verified && writes.Any(a => !a.ResolvedAt.HasValue);
            // Una reserva activa o un envío sin resolver prevalece incluso sobre un estado terminal.
            if (activeTasks.Contains(task.Id) || unresolved) return (task, true);
            if (task.Status is AccessRemediationStatuses.Cancelled or AccessRemediationStatuses.Rejected)
            {
                if (!task.IsDryRunOnly && (task.ExecutedAt.HasValue
                    && !AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(task.ResultSummary)
                    || AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(0, task.ResultSummary))) return (task, true);
                continue;
            }
            if (task.Status is AccessRemediationStatuses.Closed or AccessRemediationStatuses.Verified) continue;
            if (task.Status == AccessRemediationStatuses.Failed && (task.IsDryRunOnly
                || !AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(1, task.ResultSummary)
                || writes.Length > 0 && writes.All(a => a.ResolvedAt.HasValue))) continue;
            return (task, true);
        }
        return (tasks[0], false);
    }
}
