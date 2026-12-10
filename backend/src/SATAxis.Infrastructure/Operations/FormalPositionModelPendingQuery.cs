using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class FormalPositionModelPendingQuery
{
    internal static async Task<bool> AnyAsync(SataxisDbContext db, IReadOnlyCollection<long> positionIds, long? exceptTaskId,
        CancellationToken ct, bool includeUnitModels = true)
    {
        if (positionIds.Count == 0) return false;
        var unitIds = includeUnitModels ? await db.OrganizationUnitPositions.AsNoTracking().Where(x => positionIds.Contains(x.PositionId))
            .Select(x => x.OrganizationUnitId).Distinct().ToArrayAsync(ct) : [];
        var pending = new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Queued,
            ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed };
        var tasks = await ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id != exceptTaskId && pending.Contains(x.Status)
                && (x.EntityType == nameof(Position) && x.EntityId.HasValue && positionIds.Contains(x.EntityId.Value)
                    || x.EntityType == nameof(OrganizationUnit) && x.EntityId.HasValue && unitIds.Contains(x.EntityId.Value)
                    || x.EntityType == nameof(PositionLaborRole)))
            .Select(x => new { x.EntityType, x.PayloadJson }).ToArrayAsync(ct);
        foreach (var task in tasks)
        {
            if (task.EntityType != nameof(PositionLaborRole)) return true;
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var positions = FormalRoleLinkChangeScope.ReadPositionIds(payload.RootElement.GetProperty("beforeJson").GetString()!,
                payload.RootElement.GetProperty("afterJson").GetString()!);
            if (positions.Intersect(positionIds).Any()) return true;
        }
        return false;
    }
}
