using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationalNoticeService
{
    private sealed record LinkedAccess(bool Pending, bool Failed, bool Rejected, bool Cancelled, bool Warnings, string Cycle, string ResultSummary = "")
    {
        public IReadOnlyList<SATAxis.Application.Notifications.NotificationMetricGroupDto> Metrics { get; init; } = [];
        public IReadOnlyList<SATAxis.Application.Notifications.NotificationAccessResolutionDto> Resolutions { get; init; } = [];
    }

    private static async Task<LinkedAccess> ReadLinkedAccessAsync(SataxisDbContext db, long[] causeIds, CancellationToken ct)
    {
        var origins = await db.Set<AccessRemediationTaskOrigin>().AsNoTracking()
            .Where(origin => causeIds.Contains(origin.ExecutionQueueItemId)).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<AccessRemediationTaskOrigin>()
                     .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            var previousCause = entry.Property(origin => origin.ExecutionQueueItemId).OriginalValue;
            var previousAccess = entry.Property(origin => origin.AccessRemediationTaskId).OriginalValue;
            origins.RemoveAll(origin => origin.ExecutionQueueItemId == previousCause && origin.AccessRemediationTaskId == previousAccess);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted && causeIds.Contains(entry.Entity.ExecutionQueueItemId))
                origins.Add(entry.Entity);
        }
        var causalIds = origins.Select(origin => origin.AccessRemediationTaskId).Distinct().ToArray();
        if (causalIds.Length == 0) return new(false, false, false, false, false, "");
        var queue = ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters();
        // La cola de un acceso compartido puede estar bajo otra operación. Sus hijos
        // (incluida la consulta física de cierre del receptor) también pertenecen al trabajo pendiente.
        var sharedRoots = await queue.Where(item => !item.IsDeleted && item.EntityType == nameof(AccessRemediationTask)
            && item.EntityId.HasValue && causalIds.Contains(item.EntityId.Value)).Select(item => item.Id).ToArrayAsync(ct);
        sharedRoots = sharedRoots.Concat(db.ChangeTracker.Entries<ExecutionQueueItem>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified && !entry.Entity.IsDeleted
                && entry.Entity.EntityType == nameof(AccessRemediationTask) && entry.Entity.EntityId.HasValue
                && causalIds.Contains(entry.Entity.EntityId.Value))
            .Select(entry => entry.Property(item => item.Id).CurrentValue)).Distinct().ToArray();
        var sharedSnapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, sharedRoots, true, ct);
        var sharedScope = await ReadScopeTasksAsync(db, sharedRoots, ct);
        var descendantIds = await queue.Where(item => !item.IsDeleted && sharedScope.Ids.Contains(item.Id)
            && item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue).Select(item => item.EntityId!.Value).ToArrayAsync(ct);
        var localIds = db.ChangeTracker.Entries<ExecutionQueueItem>().Where(entry => entry.State is EntityState.Added or EntityState.Modified
            && !entry.Entity.IsDeleted && sharedScope.Ids.Contains(entry.Property(item => item.Id).CurrentValue)
            && entry.Entity.EntityType == nameof(AccessRemediationTask) && entry.Entity.EntityId.HasValue)
            .Select(entry => entry.Entity.EntityId!.Value);
        var ids = causalIds.Concat(descendantIds).Concat(localIds).Distinct().ToArray();
        var tasks = await AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(task => ids.Contains(task.Id)).ToListAsync(ct);
        foreach (var tracked in db.ChangeTracker.Entries<AccessRemediationTask>().Where(entry => ids.Contains(entry.Entity.Id)
            && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            tasks.RemoveAll(task => task.Id == tracked.Entity.Id);
            if (tracked.State != EntityState.Deleted) tasks.Add(tracked.Entity);
        }
        tasks.RemoveAll(task => task.IsDeleted);
        var attempts = await AccessRemediationDependencyQuery.SapAttemptsReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(attempt => ids.Contains(attempt.AccessRemediationTaskId)).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<SapRoleWriteAttempt>().Where(entry => ids.Contains(entry.Entity.AccessRemediationTaskId)
                     && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            attempts.RemoveAll(attempt => attempt.Id == entry.Entity.Id);
            if (entry.State != EntityState.Deleted) attempts.Add(entry.Entity);
        }
        var uncertain = attempts.Any(attempt => !attempt.IsDeleted && !attempt.ResolvedAt.HasValue);
        var failedIds = await queue.Where(item => !item.IsDeleted && item.EntityType == nameof(AccessRemediationTask)
            && item.EntityId.HasValue && ids.Contains(item.EntityId.Value) && item.Status == ExecutionQueueStatuses.Failed)
            .Select(item => item.Id).ToArrayAsync(ct);
        var resources = failedIds.Length == 0 ? [] : await ExecutionQueueDependencyQuery.ResourcesReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(resource => failedIds.Contains(resource.ExecutionQueueItemId)).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItemResource>().Where(entry => failedIds.Contains(entry.Entity.ExecutionQueueItemId)))
        {
            resources.RemoveAll(resource => resource.Id == entry.Entity.Id);
            if (entry.State != EntityState.Deleted) resources.Add(entry.Entity);
        }
        var reserved = resources.Any(resource => !resource.IsDeleted);
        var failedAccessIds = sharedSnapshots.Where(snapshot => snapshot.Task.Status is ExecutionQueueStatuses.Failed
                or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            .Where(snapshot => snapshot.Task.EntityType == nameof(AccessRemediationTask) && snapshot.Task.EntityId.HasValue)
            .Select(snapshot => snapshot.Task.EntityId!.Value).ToHashSet();
        var pending = sharedSnapshots.Any(snapshot => snapshot.NotificationPending)
            || tasks.Any(task => !failedAccessIds.Contains(task.Id) && task.Status is not (AccessRemediationStatuses.Verified
            or AccessRemediationStatuses.Closed or AccessRemediationStatuses.Cancelled or AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Failed));
        var failed = uncertain || reserved || tasks.Any(task => task.Status == AccessRemediationStatuses.Failed)
            || sharedSnapshots.Any(snapshot => snapshot.NotificationOutcome == ExecutionQueueStatuses.Failed);
        // Las consultas derivadas no redefinen el ciclo de la operación que las causó.
        var cycleTasks = tasks.Where(task => causalIds.Contains(task.Id) && task.RemediationType != AccessRemediationTypes.RecipientClosureVerification).ToArray();
        if (cycleTasks.Length == 0) cycleTasks = tasks.Where(task => causalIds.Contains(task.Id)).ToArray();
        var resolved = await ObsoleteAccessCancellationQuery.ReadAsync(db, causeIds, tasks, ct);
        return new(pending, failed,
            tasks.Any(task => task.Status == AccessRemediationStatuses.Rejected),
            tasks.Any(task => task.Status == AccessRemediationStatuses.Cancelled && !resolved.ContainsKey(task.Id)),
            sharedScope.Warnings || sharedSnapshots.Any(snapshot => HasWarnings(snapshot.Task.ResultJson))
                || tasks.Any(task => task.IsDryRunOnly || task.Status == AccessRemediationStatuses.Closed),
            string.Join("|", cycleTasks.OrderBy(task => task.Id).Select(task => $"{task.Id}:{task.NotificationCycleId:D}")),
            NotificationResultCounts.Access(tasks))
        { Metrics = NotificationResultCounts.AccessMetrics(tasks), Resolutions = resolved.Values.ToArray() };
    }
}
