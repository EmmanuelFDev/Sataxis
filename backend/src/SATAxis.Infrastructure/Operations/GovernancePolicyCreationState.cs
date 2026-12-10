using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>La reserva usa el estado Inactive existente; la autoridad del alta es su checkpoint persistido.</summary>
internal static class GovernancePolicyCreationState
{
    internal static async Task<HashSet<long>> PendingIdsAsync(SataxisDbContext db, string entityType,
        IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var creations = from snapshot in db.AccessChangeEntitySnapshots.AsNoTracking()
            join item in ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking() on snapshot.ExecutionQueueItemId equals item.Id
            where !snapshot.IsDeleted && !item.IsDeleted && snapshot.EntityType == entityType && ids.Contains(snapshot.EntityId)
                && item.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle && item.OperationType == ExecutionOperationTypes.Create
            select new { snapshot.EntityId, snapshot.AppliedAt };
        creations = creations.Concat(db.ModelChangeRequests.AsNoTracking()
            .Where(x => x.EntityType == entityType && ids.Contains(x.EntityId) && x.OperationType == ExecutionOperationTypes.Create)
            .Select(x => new { x.EntityId, x.AppliedAt }));
        var states = await creations.GroupBy(x => x.EntityId).Select(group => new
        {
            Id = group.Key, Applied = group.Any(x => x.AppliedAt != null)
        }).ToArrayAsync(ct);
        return states.Where(x => !x.Applied).Select(x => x.Id).ToHashSet();
    }

    internal static async Task<bool> IsPendingAsync(SataxisDbContext db, string entityType, long id, CancellationToken ct)
        => (await PendingIdsAsync(db, entityType, [id], ct)).Contains(id);
}
