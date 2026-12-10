using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

internal static class AccessRemediationTaskDefinitionWriter
{
    internal static bool IsFrozen(AccessRemediationTask task) =>
        task.Status is AccessRemediationStatuses.Running or AccessRemediationStatuses.VerificationPending;

    internal static async Task<bool> IsReservedAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct) =>
        IsFrozen(task) || await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().AnyAsync(x =>
            !x.IsDeleted && x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id
            && (x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Scheduled
                || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Retry
                || x.Status == ExecutionQueueStatuses.Paused), ct);

    internal static async Task<ExecutionQueueItem[]> LockExecutionsAsync(SataxisDbContext db, long taskId, CancellationToken ct)
    {
        var running = ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.EntityType == nameof(AccessRemediationTask) && x.EntityId == taskId
                && x.Status == ExecutionQueueStatuses.Running);
        var claimed = await running.ToArrayAsync(ct);
        if (claimed.Length > 0) return claimed;
        // Sólo se reservan trabajos que todavía pueden iniciar. Un trabajo ya
        // Running congela la definición, pero su heartbeat debe seguir escribiendo.
        // El índice permite filtrar estado antes de acceder a las filas de negocio.
        var query = db.Database.IsSqlServer()
            ? db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM sataxis.ExecutionQueueItem WITH (UPDLOCK, HOLDLOCK, ROWLOCK, FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity)) WHERE EntityType = {nameof(AccessRemediationTask)} AND EntityId = {taskId} AND Status <> {ExecutionQueueStatuses.Running}")
            : db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == taskId && x.Status != ExecutionQueueStatuses.Running);
        var reserved = await query.IgnoreQueryFilters().AsNoTracking().ToArrayAsync(ct);
        // Un reclamo anterior a la reserva puede haber cruzado la primera lectura.
        // Los reclamos posteriores esperan las filas/rangos aún no ejecutados.
        return reserved.Concat(await running.ToArrayAsync(ct)).ToArray();
    }

    // null: dejó de ser reutilizable; false: sólo admite otro origen; true: actualizada.
    // El delegado es exclusivamente interno; nunca ejecuta el Conector.
    internal static Task<bool?> TryUpdateAsync(SataxisDbContext db, AccessRemediationTask task,
        Func<CancellationToken, Task> update, CancellationToken cancellationToken)
    {
        return db.Database.IsRelational()
            ? SataxisEfTransaction.ExecuteAsync(db, UpdateAsync, cancellationToken)
            : UpdateAsync(cancellationToken);

        async Task<bool?> UpdateAsync(CancellationToken ct)
        {
            if (db.Entry(task).State == EntityState.Modified)
                throw new InvalidOperationException("La reutilización encontró cambios pendientes sobre la tarea; no se pueden descartar al releer su estado.");

            if (db.Database.IsSqlServer())
            {
                // La reserva dura hasta guardar, incluso si otro Worker intenta iniciar
                // la tarea entre esta lectura y la actualización de su definición.
                var exists = await db.AccessRemediationTasks.FromSqlInterpolated(
                        $"SELECT * FROM sataxis.AccessRemediationTask WITH (UPDLOCK, HOLDLOCK) WHERE Id = {task.Id}")
                    .IgnoreQueryFilters().AsNoTracking().AnyAsync(ct);
                if (!exists) return null;
            }
            await db.Entry(task).ReloadAsync(ct);
            if (db.Entry(task).State == EntityState.Detached || task.IsDeleted) return null;
            if (IsFrozen(task)) return false;
            if (task.Status is not (AccessRemediationStatuses.Created or AccessRemediationStatuses.PendingApproval
                or AccessRemediationStatuses.Approved or AccessRemediationStatuses.PendingExecution)) return null;

            // El Worker reclama la cola antes de leer la definición. Reservar las
            // filas de cola evita que ese reclamo se cruce con esta actualización.
            var jobs = await LockExecutionsAsync(db, task.Id, ct);
            if (jobs.Any(x => !x.IsDeleted && x.Status == ExecutionQueueStatuses.Running)) return false;

            await update(ct);
            await db.SaveChangesAsync(ct);
            return true;
        }
    }
}
