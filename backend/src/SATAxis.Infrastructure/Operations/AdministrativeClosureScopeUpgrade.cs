using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class AdministrativeClosureScopeUpgrade
{
    internal static async Task BeforeCancellationAsync(SataxisDbContext db, ExecutionQueueItem item, CancellationToken ct)
    {
        var items = new List<ExecutionQueueItem> { item };
        if (item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue)
        {
            var origins = await db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
                .Where(row => !row.IsDeleted && row.AccessRemediationTaskId == item.EntityId.Value)
                .Select(row => row.ExecutionQueueItemId).ToArrayAsync(ct);
            items.AddRange(await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, origins)
                .AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted).ToArrayAsync(ct));
        }
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, items, ct);
        if (!ancestors.Values.Any(row => AdministrativeClosureMetadata.HasLegacyScope(row.ResultJson))) return;
        // La lectura original de BD comprueba el cierre anterior antes de guardar la cancelación.
        // Cualquier otro cambio simultáneo conserva una huella diferente y no queda reconocido.
        var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, ancestors.Keys.ToArray(), false, ct);
        foreach (var snapshot in snapshots)
        {
            var closure = snapshot.Summary.AdministrativeClosure;
            if (closure is null || !string.IsNullOrWhiteSpace(snapshot.AdministrativeClosureBlockReason)
                || !AdministrativeClosureMetadata.HasLegacyScope(snapshot.Task.ResultJson)) continue;
            var row = db.ExecutionQueueItems.Local.FirstOrDefault(row => row.Id == snapshot.Task.Id)
                ?? await db.ExecutionQueueItems.SingleAsync(row => row.Id == snapshot.Task.Id, ct);
            var updated = AdministrativeClosureMetadata.AddScopeAlias(row.ResultJson, closure, snapshot.AdministrativeClosureScopeVersion);
            if (updated == row.ResultJson) continue;
            row.ResultJson = updated;
            db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog { ExecutionQueueItemId = row.Id,
                Message = "Se actualizó la versión del seguimiento cerrado. Se conserva su decisión original.",
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { closure.ScopeVersion,
                    RecognizedScopeVersion = snapshot.AdministrativeClosureScopeVersion }) });
        }
    }
}
