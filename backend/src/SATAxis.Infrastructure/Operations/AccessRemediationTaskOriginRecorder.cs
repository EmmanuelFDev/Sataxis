using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessRemediationTaskOriginRecorder
{
    // Se invoca dentro de la transacción de reconciliación de la Persona.
    public static async Task RecordAsync(SataxisDbContext db, AccessRemediationTask task,
        long? originQueueItemId, CancellationToken cancellationToken, bool cancellation = false)
    {
        if (!originQueueItemId.HasValue) return;
        if (originQueueItemId.Value <= 0)
            throw new InvalidOperationException("El trabajo de origen debe tener una identidad interna válida.");
        if (task.AccountId.HasValue && (task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue
            || task.RemediationType == AccessRemediationTypes.RecipientClosureVerification))
        {
            var personId = await db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == task.AccountId && !x.IsDeleted).Select(x => x.PersonId).SingleOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException("La Cuenta no conserva una Identidad para comprobar el alcance de la tarea.");
            var operation = cancellation ? "Cancel" : task.RemediationType == AccessRemediationTypes.RecipientClosureVerification
                ? "Query" : task.RemediationType.Contains("Revoke", StringComparison.OrdinalIgnoreCase)
                ? "Revoke" : "Grant";
            var error = await new PolicyAccessReconciliationExecutionScopeService(db)
                .ValidateAsync(task, personId, operation, cancellationToken, originQueueItemId);
            if (error is not null) throw new InvalidOperationException(error);
        }
        if (task.Id == 0)
        {
            task.ApprovalOriginExecutionQueueItemId ??= originQueueItemId;
            await db.SaveChangesAsync(cancellationToken);
        }
        var context = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
        if (context is null || context is { Origin: "Absent", OriginTaskId: null })
        {
            var resolved = await OperationReasonContextStorage.FromOriginAsync(db, originQueueItemId.Value,
                task.Justification, task.RequiresJustification, cancellationToken);
            context = context is null ? resolved : context with { OriginTaskId = resolved?.OriginTaskId,
                InitiatorUserId = resolved?.InitiatorUserId, InitiatorKind = resolved?.InitiatorKind ?? "Unknown" };
        }
        if (context is not null) task.OperationReasonContextJson = OperationReasonContextStorage.Write(context);
        var origins = db.Set<AccessRemediationTaskOrigin>();
        if (await origins.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.ExecutionQueueItemId == originQueueItemId.Value
                && x.AccessRemediationTaskId == task.Id, cancellationToken))
        {
            await db.SaveChangesAsync(cancellationToken);
            return;
        }
        origins.Add(new AccessRemediationTaskOrigin
        {
            ExecutionQueueItemId = originQueueItemId.Value,
            AccessRemediationTaskId = task.Id
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}
