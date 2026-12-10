using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

internal static class CatalogDeletionDisplayQuery
{
    internal sealed class PendingChange
    {
        public long EntityId { get; init; }
        public Guid PublicId { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public long Id { get; init; }
    }

    internal static IQueryable<PendingChange> Pending(SataxisDbContext db, string entityType)
        => IncludeRequests(db, PendingJobs(db, entityType), entityType, deletion: true);

    internal static IQueryable<PendingChange> IncludeRequests(SataxisDbContext db,
        IQueryable<ExecutionQueueItem> jobs, string entityType, bool deletion)
    {
        var requests = Operations.ModelChangeAdmissionGuard.OpenRequests(db)
            .Where(x => x.EntityType == entityType && (x.OperationType == ExecutionOperationTypes.Delete) == deletion);
        return jobs.Where(x => x.EntityId.HasValue && !db.ModelChangeRequests.Any(r => r.ExecutionQueueItemId == x.Id))
            .Select(x => new PendingChange
            {
                EntityId = x.EntityId!.Value, PublicId = x.PublicId, CreatedAt = x.CreatedAt, Id = x.Id
            }).Concat(requests.Select(x => new PendingChange
            {
                EntityId = x.EntityId, PublicId = x.PublicId, CreatedAt = x.CreatedAt, Id = x.Id
            }));
    }

    internal static IQueryable<ExecutionQueueItem> PendingJobs(SataxisDbContext db, string entityType)
    {
        var governedTypes = GovernedExecutionQueueJobTypes.All.ToArray();
        return ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .BlockingModelOperations()
            .Where(x => !x.IsDeleted && x.EntityType == entityType
                && x.OperationType == ExecutionOperationTypes.Delete && x.EntityId.HasValue
                // En una definición agregada, Delete puede corresponder a un acceso hijo.
                && (entityType != nameof(BusinessApplication) || x.JobType != ExecutionQueueTypes.AccessModelReconciliation)
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running
                    || x.Status == ExecutionQueueStatuses.Failed
                        && (x.EntitySequence.HasValue || governedTypes.Contains(x.JobType))));
    }
}
