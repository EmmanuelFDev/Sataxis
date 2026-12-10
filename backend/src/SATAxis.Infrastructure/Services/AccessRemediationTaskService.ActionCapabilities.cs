using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessRemediationTaskService
{
    private static bool IsActiveProcessing(ExecutionQueueItem item) => item.Status is ExecutionQueueStatuses.Queued
        or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused;

    private async Task RequireNoActiveProcessingAsync(AccessRemediationTask task, CancellationToken ct)
    {
        var active = await AccessRemediationProcessingQuery.Active(_db, task.Id).AsNoTracking().AnyAsync(ct);
        if (active) throw new InvalidOperationException("La operación tiene una ejecución u observación activa en el Worker. Espere su resultado antes de continuar.");
    }
}
