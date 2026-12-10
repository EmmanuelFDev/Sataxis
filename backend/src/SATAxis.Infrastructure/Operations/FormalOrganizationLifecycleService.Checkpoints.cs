using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class FormalOrganizationLifecycleService
{
    private async Task CaptureDeletionAsync<T>(T entity, UseCaseResponse prepared, CancellationToken ct) where T : PublicEntity
    {
        if ((int)prepared.Status >= 400) return;
        if (prepared.Value is not AccessChangeTaskDto task)
            throw new InvalidOperationException("No se pudo registrar la baja gobernada completa.");
        var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
        var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        if (snapshot.ApplicationCheckpointJson is null)
            await GovernedCommandApplicationCheckpoint.CaptureAsync<T>(_db, taskId, entity.Id, ct);
    }

    private async Task<GovernedCommandApplicationCheckpoint?> ReadDeletionAsync<T>(T entity, long? taskId,
        object current, object proposed, CancellationToken ct, IReadOnlyList<string>? operations = null) where T : PublicEntity
    {
        if (!taskId.HasValue)
        {
            if (!entity.IsDeleted) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, typeof(T).Name, entity.Id, ct);
            return null;
        }
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId.Value
            && x.EntityType == typeof(T).Name && x.EntityId == entity.Id && !x.IsDeleted && x.RevertedAt == null, ct);
        var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, typeof(T).Name, entity.Id,
            ExecutionQueueTypes.FormalOrganizationLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.Delete], ct);
        checkpoint.RequireOperations(operations ?? [ExecutionOperationTypes.Delete]);
        if (!checkpoint.Applied)
        {
            checkpoint.RequireVersion(entity.RowVersion);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(current), snapshot.BeforeJson);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(proposed), snapshot.AfterJson);
        }
        return checkpoint;
    }
}
