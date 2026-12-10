using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Application.Abstractions;

namespace SATAxis.Infrastructure.Operations;

internal sealed record DetachedAccessRetry(ExecutionQueueItem Item, long OriginId);

internal static class ExecutionQueueFollowUpScopeQuery
{
    // Los reintentos antiguos sin padre pertenecen al paquete sólo si la tarea
    // conserva un único origen explícito dentro de él. Compartir Persona no basta.
    internal static async Task<IReadOnlyList<DetachedAccessRetry>> DetachedRetriesAsync(
        SataxisDbContext db, IReadOnlyCollection<long> knownIds, CancellationToken ct, bool includeKnownRetries = false)
    {
        if (knownIds.Count == 0) return [];
        var taskIds = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, knownIds).AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted && item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue
                && (item.JobType == ExecutionQueueTypes.AccessRemediationExecution || item.JobType == ExecutionQueueTypes.GrantPermission
                    || item.JobType == ExecutionQueueTypes.RevokePermission))
            .Select(item => item.EntityId!.Value).Distinct().ToArrayAsync(ct);
        if (taskIds.Length == 0) return [];
        var origins = await db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            .Where(origin => !origin.IsDeleted && taskIds.Contains(origin.AccessRemediationTaskId))
            .Select(origin => new { TaskId = origin.AccessRemediationTaskId, OriginId = origin.ExecutionQueueItemId }).Distinct().ToArrayAsync(ct);
        var uniqueOrigins = origins.GroupBy(row => row.TaskId).Where(group => group.Count() == 1 && knownIds.Contains(group.Single().OriginId))
            .ToDictionary(group => group.Key, group => group.Single().OriginId);
        var eligibleIds = uniqueOrigins.Keys.ToArray();
        if (eligibleIds.Length == 0) return [];
        var retries = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted && (includeKnownRetries || !knownIds.Contains(item.Id)) && !item.ParentExecutionQueueItemId.HasValue
                && item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue && eligibleIds.Contains(item.EntityId.Value)
                && (item.JobType == ExecutionQueueTypes.AccessRemediationExecution || item.JobType == ExecutionQueueTypes.GrantPermission
                    || item.JobType == ExecutionQueueTypes.RevokePermission)).ToArrayAsync(ct);
        return retries.Select(item => new DetachedAccessRetry(item, uniqueOrigins[item.EntityId!.Value])).ToArray();
    }
}
