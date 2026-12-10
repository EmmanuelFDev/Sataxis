using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

internal static class TechnicalPlatformPendingChanges
{
    public static Task<bool> ExistsAsync(SataxisDbContext db, long id, long? excludedTaskId, CancellationToken ct)
        => ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.EntityType == nameof(TechnicalPlatform) && x.EntityId == id && x.Id != excludedTaskId
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), ct);
}
