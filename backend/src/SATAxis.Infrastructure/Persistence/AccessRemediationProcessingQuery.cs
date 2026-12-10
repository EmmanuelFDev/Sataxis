using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

internal static class AccessRemediationProcessingQuery
{
    public static IQueryable<ExecutionQueueItem> ForTasks(SataxisDbContext db, IReadOnlyCollection<long> taskIds)
        => AllTasks(db).Where(x => taskIds.Contains(x.EntityId!.Value));

    public static IQueryable<ExecutionQueueItem> AllTasks(SataxisDbContext db)
        => ExecutionQueueDependencyQuery.ReadCommitted(db).Where(x => !x.IsDeleted
            && x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue
            && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution || x.JobType == ExecutionQueueTypes.AccessRemediationObservation
                || x.JobType == ExecutionQueueTypes.GrantPermission || x.JobType == ExecutionQueueTypes.RevokePermission));

    public static IQueryable<ExecutionQueueItem> Active(SataxisDbContext db, long taskId)
        => Active(db, [taskId]);

    public static IQueryable<ExecutionQueueItem> Active(SataxisDbContext db, IReadOnlyCollection<long> taskIds)
        => ForTasks(db, taskIds).Where(x => x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Scheduled
            || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Paused);
}
