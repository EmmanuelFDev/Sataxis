using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysSecurityCatalogService
{
    private async Task CaptureSecurityDeleteAsync<TEntity>(TEntity entity, UseCaseResponse response, CancellationToken ct)
        where TEntity : PublicEntity
    {
        if ((int)response.Status >= 400 || response.Value is not AccessChangeTaskDto task)
            throw new InvalidOperationException("No se pudo registrar la baja gobernada de seguridad.");
        var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(SecurityDb).AsNoTracking()
            .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
        await GovernedCommandApplicationCheckpoint.CaptureAsync<TEntity>(SecurityDb, taskId, entity.Id, ct);
    }

    private async Task<GovernedCommandApplicationCheckpoint?> ReadSecurityDeleteAsync(PublicEntity entity, long? taskId, CancellationToken ct)
    {
        if (taskId is null) return null;
        var snapshot = await SecurityDb.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(SecurityDb, taskId, entity.GetType().Name, entity.Id,
            ExecutionQueueTypes.OperationalCatalogLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.Delete], ct);
        checkpoint.RequireOperations([ExecutionOperationTypes.Delete]);
        return checkpoint;
    }
}
