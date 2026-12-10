using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Comprueba la reserva y lee el alcance ya confirmado por la aplicación del modelo.</summary>
internal sealed class ContextualModelPopulationReconciliationCheckpointService(SataxisDbContext db)
{
    public async Task<PolicyAccessReconciliationCheckpoint> ConfirmAsync(long queueId, string workerName, CancellationToken cancellationToken)
    {
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(x => x.Id == queueId && !x.IsDeleted, cancellationToken);
        if (queue.Status != ExecutionQueueStatuses.Running || string.IsNullOrWhiteSpace(workerName)
            || queue.LockedByWorkerName != workerName || queue.LockedUntil <= DateTimeOffset.UtcNow || queue.LockedUntil is null)
            throw new InvalidOperationException("El Worker no conserva la reserva del trabajo para confirmar su población.");
        if (queue.EntityType != nameof(OrganizationUnitPosition) || queue.JobType != ExecutionQueueTypes.AccessModelReconciliation)
            throw new InvalidOperationException("El alcance conservado no corresponde al cambio contextual de esta tarea.");
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => !x.IsDeleted && x.RevertedAt == null
            && x.ExecutionQueueItemId == queueId && x.EntityType == queue.EntityType && x.EntityId == queue.EntityId, cancellationToken);
        if (!snapshot.AppliedAt.HasValue)
            throw new InvalidOperationException("El modelo contextual todavía no fue aplicado; no puede confirmar ni ampliar su población.");
        return ModelPopulationReconciliationCheckpointService.RequireAppliedScope(queue, snapshot);
    }
}
