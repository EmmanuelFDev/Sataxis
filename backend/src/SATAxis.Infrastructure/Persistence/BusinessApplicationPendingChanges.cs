using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static class BusinessApplicationPendingChanges
{
    public static async Task RequireAvailableAsync(SataxisDbContext db, long id, CancellationToken ct, UpdateIntent? intent = null)
    {
        var scope = db.ApplicationDefinitionExecution;
        if (scope is not null && await db.BusinessApplications.AnyAsync(x => x.Id == id && x.PublicId == scope.ApplicationId, ct)) return;
        var pending = await ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted
            && x.EntityType == nameof(BusinessApplication) && x.EntityId == id
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Scheduled
                || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed)).ToListAsync(ct);
        if (pending.Any(task => !IndependentResponsibilityChange.CanShare(task, intent,
                BusinessApplicationManagementService.ModelVariant, BusinessApplicationManagementService.ModelOwnerFields)))
            throw new ResourceVersionConflictException("La Aplicación tiene un cambio pendiente o fallido; resuelva esa tarea antes de modificar su definición.");
    }
}
