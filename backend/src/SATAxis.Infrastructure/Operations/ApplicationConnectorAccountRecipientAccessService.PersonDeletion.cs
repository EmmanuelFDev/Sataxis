using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    public async Task<PersonDeletionAccountResult> RetirePersonDeletionAccountsByInternalIdAsync(long internalPersonId, long[] internalAccountIds,
        long internalAuthorizationTaskId, CancellationToken cancellationToken = default)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleAsync(x => x.Id == internalAuthorizationTaskId && !x.IsDeleted, cancellationToken);
        var definition = PersonDeletionDefinition.Read(task.PayloadJson);
        if (task.EntityType != nameof(Person) || task.EntityId != internalPersonId || task.OperationType != ExecutionOperationTypes.Delete
            || definition is null || definition.PersonId != internalPersonId
            || !definition.Accounts.Select(x => x.Id).Order().SequenceEqual(internalAccountIds.Order()))
            throw new InvalidOperationException("La tarea no autoriza el retiro de estas Cuentas de Identidad.");
        await ModelChangeApprovalGate.RequireAsync(_db, internalAuthorizationTaskId, cancellationToken);
        var reason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
            ?? throw new InvalidOperationException("La eliminación no conserva la procedencia del Motivo.");
        var pending = new HashSet<long>();
        var attention = false;
        foreach (var id in internalAccountIds)
        {
            var account = await _db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == id, cancellationToken);
            if (account.PersonId != internalPersonId)
                throw new InvalidOperationException("La Cuenta ya no pertenece a la Identidad cuya eliminación se aprobó.");
            if (account.IsDeleted) continue;
            var context = await LoadAccountLifecycleContextAsync(internalPersonId, id, cancellationToken)
                ?? throw new InvalidOperationException("No se pudo leer la Cuenta incluida en la eliminación.");
            if (ActiveEntityStatuses.Contains(account.Status))
            {
                account.Status = "Inactive";
                await WriteAccountLifecycleAuditAsync("AccountDeactivated", account, reason.Reason,
                    "Se desactivó la Cuenta dentro de la eliminación aprobada de su Identidad.", internalAuthorizationTaskId, cancellationToken);
            }
            var connectorIds = await ActiveAccountTechnicalConnectionIdsAsync(id, cancellationToken);
            await CancelPendingGrantTasksForInactiveAccountAsync(id, connectorIds, cancellationToken);
            foreach (var link in context.Links.Where(x => !x.IsDeleted))
            {
                if (link.Status != RecipientRetirementSnapshot.Retiring)
                    await StartRetirementAsync(context.Person, account, link, reason.Reason, cancellationToken,
                        reason.Context, internalAuthorizationTaskId);
                else await TryCompleteRetirementAsync(link, account, cancellationToken);
                if (link.IsDeleted) continue;
                var retirement = RecipientRetirementSnapshot.Read(link.RetirementSnapshotJson)
                    ?? throw new InvalidOperationException("El receptor no conserva el alcance verificable de su retiro.");
                var accessTasks = await _db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => retirement.TaskIds.Contains(x.Id)).ToArrayAsync(cancellationToken);
                if (accessTasks.Length != retirement.TaskIds.Length)
                    throw new InvalidOperationException("El retiro perdió una tarea de acceso. Revise su evidencia antes de continuar.");
                foreach (var accessTask in accessTasks.Where(x => x.Status != AccessRemediationStatuses.Verified || !x.VerifiedAt.HasValue))
                {
                    if (accessTask.Status == AccessRemediationStatuses.Verified)
                        throw new InvalidOperationException("Una revocación figura verificada sin fecha de verificación. Revise su evidencia antes de continuar con la eliminación.");
                    pending.Add(accessTask.Id);
                    attention |= accessTask.Status is AccessRemediationStatuses.Failed or AccessRemediationStatuses.Rejected
                        or AccessRemediationStatuses.Cancelled;
                }
                if (retirement.TaskIds.Length == 0)
                    throw new InvalidOperationException("El receptor no pudo cerrar su retiro sin destinos; revise su identidad y sus vínculos.");
                if (accessTasks.All(x => x.Status == AccessRemediationStatuses.Verified && x.VerifiedAt.HasValue))
                    throw new InvalidOperationException("El retiro tiene tareas verificadas, pero su evidencia actual todavía no acredita el cierre del receptor. Revise sus observaciones.");
            }
            if (context.Links.Any(x => !x.IsDeleted)) continue;
            if (await ValidateAccountDeleteBlockersAsync(context, cancellationToken) is not null)
                throw new InvalidOperationException($"La Cuenta «{account.Username}» conserva tareas pendientes o acceso técnico observado. Revise sus tareas y su evidencia antes de completar la eliminación.");
            var connections = await _db.AccountTechnicalConnections.IgnoreQueryFilters()
                .Where(x => x.AccountId == id && !x.IsDeleted).ToArrayAsync(cancellationToken);
            var recipientIds = definition.Recipients.Select(x => x.Id).ToArray();
            var ownedRecipients = await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AsNoTracking()
                .Where(x => recipientIds.Contains(x.Id) && x.AccountTechnicalConnection.AccountId == id).Select(x => x.Id).ToArrayAsync(cancellationToken);
            var before = AccountSnapshot(account, ownedRecipients, connections.Select(x => x.Id).ToArray(), false);
            var deletedAt = DateTimeOffset.UtcNow;
            foreach (var connection in connections)
            {
                connection.IsDeleted = true;
                connection.DeletedAt = deletedAt;
                connection.UpdatedAt = deletedAt;
            }
            account.IsDeleted = true;
            account.DeletedAt = deletedAt;
            account.UpdatedAt = deletedAt;
            await _db.SaveChangesAsync(cancellationToken);
            await WriteAccountLifecycleAuditAsync("AccountDeleted", account.PublicId, before,
                before with { IsDeleted = true, OwnedRelationsDeleted = true }, reason.Reason, internalAuthorizationTaskId,
                cancellationToken, reason.Context);
            await FormalCatalogNotice.CaptureAsync(_db, account, [ExecutionOperationTypes.Delete], [], cancellationToken);
        }
        await _db.SaveChangesAsync(cancellationToken);
        return new(pending.Order().ToArray(), attention);
    }
}
