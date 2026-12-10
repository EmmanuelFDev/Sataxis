using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalCatalogLifecycleService
{
    private async Task<UseCaseResponse> CaptureDeletionCheckpointAsync<T>(UseCaseResponse prepared, long entityId, CancellationToken ct)
        where T : PublicEntity
    {
        if ((int)prepared.Status >= 400) return prepared;
        if (prepared.Value is not AccessChangeTaskDto task)
            throw new InvalidOperationException("No se pudo registrar la baja gobernada del catálogo técnico.");
        var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
        await GovernedCommandApplicationCheckpoint.CaptureAsync<T>(_db, taskId, entityId, ct);
        return prepared;
    }

    private async Task<GovernedCommandApplicationCheckpoint?> ReadDeletionCheckpointAsync(
        long? taskId, string entityType, long? entityId, string jobType, CancellationToken ct)
    {
        if (!taskId.HasValue) return null;
        // El aplicador del agregado ya validó la fotografía, las versiones y la pertenencia del hijo.
        if (_db.ApplicationDefinitionExecution is { Applying: true, TaskId: var aggregateId }
            && aggregateId == taskId && entityType is nameof(TechnicalRole) or nameof(TechnicalPermission)) return null;
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking()
            .SingleAsync(x => x.ExecutionQueueItemId == taskId && x.EntityType == entityType && x.EntityId == entityId && !x.IsDeleted, ct);
        var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, entityType, entityId!.Value,
            jobType, snapshot.AfterJson, [ExecutionOperationTypes.Delete], ct);
        checkpoint.RequireOperations([ExecutionOperationTypes.Delete]);
        return checkpoint;
    }

    private async Task RequireDeletionStateAsync<T>(GovernedCommandApplicationCheckpoint checkpoint,
        long taskId, long entityId, string before, string after, CancellationToken ct)
        where T : PublicEntity
    {
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        GovernedModelUpdateIntent.RequireSameJson(before, snapshot.BeforeJson);
        GovernedModelUpdateIntent.RequireSameJson(after, snapshot.AfterJson);
        var version = await _db.Set<T>().AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == entityId).Select(x => x.RowVersion).SingleAsync(ct);
        checkpoint.RequireVersion(version);
    }
}
