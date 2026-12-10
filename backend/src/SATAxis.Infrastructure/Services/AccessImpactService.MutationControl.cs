using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private sealed class ObsoleteAccessBeforeWriteException(string message) : Exception(message);

    // La lectura del destino puede tardar. Repetir la decisión con datos actuales,
    // sin abrir una transacción de negocio durante la llamada al Conector.
    private async Task RevalidateAccessBeforeWriteAsync(PlatformEvidenceTarget target, Account account,
        TechnicalRole? role, TechnicalPermission? permission, string operation, string? previousStatus, CancellationToken ct)
    {
        var task = await _db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == target.AccessRemediationTaskId && !x.IsDeleted, ct);
        if (task is null || task.Status != AccessRemediationStatuses.Running
            || CompletionAuthority(task) != target.ApprovedAuthority || task.AccountId != account.Id
            || task.ApprovalCount < task.RequiredApprovalCount || task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification))
            throw new InvalidOperationException("Cambió la autorización de la tarea antes del envío. Revise la operación vigente.");

        var personId = target.Person.Id;
        var current = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == account.Id && !x.IsDeleted)
            .Select(x => new { x.PersonId, x.IdentityRevision, x.Status }).SingleOrDefaultAsync(ct);
        if (current is null || current.PersonId != personId || current.IdentityRevision != account.IdentityRevision)
            throw new InvalidOperationException("Cambió la identidad de la Cuenta antes del envío a la plataforma.");

        // El Rollback conserva su propio plan y el resultado incierto del intento anterior.
        var removing = operation == TechnicalPermissionOperationTypes.Revoke
            || operation == TechnicalPermissionOperationTypes.Rollback && previousStatus == "Absent";
        if (removing && (await SharedPhysicalAccessRequirement.FindAsync(_db, account.Id, role?.Id, permission?.Id, ct)).Length > 0)
            throw new ObsoleteAccessBeforeWriteException("Otro origen requiere el mismo acceso físico. Se conservó la asignación.");
        if (operation is not (TechnicalPermissionOperationTypes.Grant or TechnicalPermissionOperationTypes.Revoke)) return;

        if (operation == TechnicalPermissionOperationTypes.Grant && !ActiveStatuses.Contains(current.Status))
            throw new ObsoleteAccessBeforeWriteException("La Cuenta dejó de estar activa antes de otorgar el acceso.");
        var scopeError = await new PolicyAccessReconciliationExecutionScopeService(_db).ValidateAsync(task, personId, operation, ct);
        if (scopeError is not null) throw new InvalidOperationException(scopeError);
        var sources = DeserializeAssignmentSources(task.AssignmentSourcesSnapshotJson);
        var invalid = await ValidateRemediationOriginAsync(task, operation, sources, ct);
        if (invalid is not null) throw new ObsoleteAccessBeforeWriteException(invalid);
        if (!removing && sources.Count > 0) return;

        var ignoreRecipient = !task.ApplicationConnectorAccountRecipientId.HasValue;
        var expected = task.TechnicalPermissionId is long permissionId
            ? await IsPermissionExpectedForAccountAsync(personId, account.Id, permissionId, ct, ignoreRecipient)
            : task.TechnicalRoleId is long roleId
                ? await IsRoleExpectedForAccountAsync(personId, account.Id, roleId, ct, ignoreRecipient)
                : throw new InvalidOperationException("La operación perdió su destino técnico.");
        if (expected == removing)
            throw new ObsoleteAccessBeforeWriteException(removing
                ? "El acceso volvió a estar justificado para esta Cuenta antes de la revocación."
                : "El acceso dejó de estar justificado para esta Cuenta antes del otorgamiento.");
    }

    internal async Task EnsureExternalMutationAllowedAsync(
        ExecutionQueueEvidenceContext? owner, long taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (owner is null) return;
        // La lectura puede durar una llamada RFC/LDAP/SQL. Volver a comprobar justo antes
        // de escribir sin retener bloqueos de la cola ni impedir renovar la reserva.
        var item = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .TagWith("SATAxis: comprobar control antes de modificar plataforma")
            .SingleOrDefaultAsync(x => x.Id == owner.InternalQueueItemId && !x.IsDeleted, cancellationToken);
        if (item is null || item.PublicId != owner.QueueItemId || item.EntityId != taskId
            || item.EntityType != nameof(AccessRemediationTask) || item.Attempts != owner.Attempt
            || item.Status != ExecutionQueueStatuses.Running || item.LockedUntil <= DateTimeOffset.UtcNow
            || item.LockedUntil is null || string.IsNullOrWhiteSpace(item.LockedByWorkerName))
            throw new ExecutionQueueLeaseLostException(owner.InternalQueueItemId, "reserva de la operación", item?.LockedByWorkerName);
        if (item.CancelRequested || item.PauseRequested)
            throw new SataxisExecutionException("EXECUTION_CONTROL_REQUESTED",
                item.CancelRequested ? "Se solicitó cancelar antes de enviar la modificación externa."
                    : "Se solicitó pausar antes de enviar la modificación externa.", false,
                resultJson: JsonSerializer.Serialize(new { phase = "AntesDePlataforma", externalMutationStarted = false }));
    }
}
