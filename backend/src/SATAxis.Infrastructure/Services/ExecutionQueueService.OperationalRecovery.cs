using SATAxis.Application.Auth;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    public async Task<ExecutionQueueItemDto?> RecoverOperabilityAsync(Guid id, RecoverOperabilityRequest request,
        CancellationToken cancellationToken = default)
    {
        var reason = request.Reason?.Trim() ?? "";
        if (reason.Length is < 1 or > 4000 || !request.AcknowledgeOpenIncidents)
            throw new InvalidOperationException("Indique un motivo (máximo 4000 caracteres) y confirme que se conserva el resultado técnico.");
        byte[] expectedVersion;
        try { expectedVersion = Convert.FromBase64String(request.RowVersion ?? ""); }
        catch (FormatException) { throw new InvalidOperationException("La versión del trabajo no es válida. Actualice su detalle."); }
        var permissions = await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, cancellationToken);
        if (!permissions.WorkerKeys.Contains(WorkerPermissions.RecoverOperability)) throw new UnauthorizedAccessException("No tiene permiso para recuperar la operabilidad.");
        if (request.CloseFollowUp)
        {
            if (!permissions.WorkerKeys.Contains(WorkerPermissions.CloseAdministrative))
                throw new UnauthorizedAccessException("No tiene permiso para cerrar el seguimiento de esta operación.");
            return await RecoverAndCloseFollowUpAsync(id, request, expectedVersion, cancellationToken);
        }
        var actor = await _db.SysUsers.AsNoTracking().Where(x => !x.IsDeleted && x.IsActive
                && (_currentSysUser!.SysUserPublicId.HasValue ? x.PublicId == _currentSysUser.SysUserPublicId : x.Id == _currentSysUser.SysUserId))
            .Select(x => x.PublicId).SingleAsync(cancellationToken);

        var found = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            // Mismo orden que el registro de propuestas. No se realizan llamadas externas
            // ni se espera progreso/heartbeat dentro de esta transacción corta.
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            if (item is null) return false;
            await _db.Entry(item).ReloadAsync(ct);
            if (!item.RowVersion.SequenceEqual(expectedVersion))
                throw new ResourceVersionConflictException("El trabajo cambió. Actualice el detalle antes de recuperar la operabilidad.");
            if (!CanRecoverModelOperability(item))
                throw new InvalidOperationException("Sólo puede recuperarse una propuesta de modelo terminada con un fallo propio o derivado.");
            if (item.ResultJson.Contains(AdministrativeClosureMetadata.PropertyName, StringComparison.Ordinal)
                && (await GovernedOperationSummaryQuery.ForTasksAsync(_db, [item.Id], false, ct)).Single().Summary.AdministrativeClosure is not null)
                throw new InvalidOperationException("El seguimiento de este resultado ya está cerrado administrativamente.");

            var descendants = await ExecutionQueueDescendantQuery.LoadAsync(_db, [item.Id], ct);
            var ids = descendants[item.Id].Select(x => x.Id).Append(item.Id).Distinct().ToArray();
            var tree = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, ids).IgnoreQueryFilters()
                .Where(x => !x.IsDeleted).ToListAsync(ct);
            // Ni una reserva vencida ni una cancelación local prueban que terminó
            // una escritura externa. Nunca se libera un destino físico aquí.
            if (tree.Any(x => x.Status == ExecutionQueueStatuses.Running || !string.IsNullOrWhiteSpace(x.LockedByWorkerName)
                    && x.LockedUntil > DateTimeOffset.UtcNow))
                throw new InvalidOperationException("Hay un trabajo en ejecución. Espere su cierre antes de recuperar la operabilidad.");
            if (tree.Any(x => UnfinishedQueueStatuses.Contains(x.Status) && x.Attempts > 0))
                throw new InvalidOperationException("Hay una ejecución iniciada sin terminar. Resuelva su pausa o cancelación antes de recuperar la operabilidad.");
            if (!tree.Any(x => x.Status == ExecutionQueueStatuses.Failed))
                throw new InvalidOperationException("La operación no conserva fallos que requieran esta recuperación.");

            var now = DateTimeOffset.UtcNow;
            // Un modelo aplicado puede tener retornos o vigencias futuras propios.
            // Recuperar un fallo actual no revoca esas programaciones autorizadas.
            var future = tree.Where(x => item.Status == ExecutionQueueStatuses.Completed && x.Id != item.Id
                    && x.Attempts == 0 && UnfinishedQueueStatuses.Contains(x.Status) && x.AvailableAt > now)
                .Select(x => x.Id).ToHashSet();
            bool added;
            do
            {
                added = false;
                foreach (var child in tree.Where(x => x.ParentExecutionQueueItemId.HasValue && future.Contains(x.ParentExecutionQueueItemId.Value)))
                    added |= future.Add(child.Id);
            } while (added);
            foreach (var unstarted in tree.Where(x => UnfinishedQueueStatuses.Contains(x.Status) && !future.Contains(x.Id)))
            {
                unstarted.Status = ExecutionQueueStatuses.Cancelled;
                unstarted.CancelRequested = true;
                unstarted.CancelRequestedAt = now;
                unstarted.CancelReason = reason;
                unstarted.FinishedAt = now;
                await AgileAssignmentRemovalReservation.ReleaseAsync(_db, unstarted, ct);
                await UpdateAccessChangeSnapshotAsync(unstarted.Id, AccessChangeSnapshotStatuses.Cancelled, null, ct);
                await CancelUnstartedRemediationAsync(unstarted, reason, ct);
                RecordProgressNotification(unstarted);
            }
            var models = tree.Where(x => (x.EntitySequence.HasValue || x.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation)
                && x.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed
                && !OperationalRecoveryMetadata.IsRecovered(x.ResultJson, x.PublicId)).ToArray();
            var modelIds = models.Select(x => x.Id).ToArray();
            var resources = await _db.ExecutionQueueItemResources.IgnoreQueryFilters()
                .Where(x => modelIds.Contains(x.ExecutionQueueItemId) && !x.IsDeleted).ToListAsync(ct);
            foreach (var model in models)
            {
                var decision = new OperationalRecoveryInfo(OperationalRecoveryMetadata.CurrentVersion,
                    model.PublicId, actor, now, reason, model.Status, true);
                model.ResultJson = OperationalRecoveryMetadata.Record(model.ResultJson, decision);
                model.WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode;
                model.LastProgressAt = now;
                // Sólo orden administrativo. Las reservas de Cuenta/Conector y
                // los intentos SAP inciertos permanecen intactos.
                foreach (var resource in resources.Where(x => x.ExecutionQueueItemId == model.Id
                             && (x.ResourceKey.StartsWith("model-entity:", StringComparison.Ordinal)
                                 || x.ResourceKey.StartsWith("person-access:", StringComparison.Ordinal)
                                 || x.ResourceKey.StartsWith("application-connector-links:", StringComparison.Ordinal))))
                    resource.IsDeleted = true;
                RecordProgressNotification(model);
                if (_audit is not null)
                    await _audit.WriteAsync("EntityOperabilityRecovered", nameof(ExecutionQueueItem), model.PublicId,
                        newValues: new { Recovery = decision, model.EntityType, model.EntityId }, justification: reason, cancellationToken: ct,
                        message: "Se recuperó la operabilidad. Se conservaron los fallos, la evidencia y las reservas de los destinos físicos.");
            }
            await _db.SaveChangesAsync(ct);
            return true;
        }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
        return found ? await GetAsync(id, cancellationToken) : null;
    }

    private static bool CanRecoverModelOperability(ExecutionQueueItem item)
        => (item.EntitySequence.HasValue || item.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation)
            && !string.IsNullOrWhiteSpace(item.EntityType) && item.EntityId.HasValue
            && item.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed
            && !IsFailedDirectScopedReconciliation(item)
            && item.WaitingReasonCode != OperationalRecoveryMetadata.WaitingReasonCode;

    private async Task<ExecutionQueueItemDto?> RecoverAndCloseFollowUpAsync(Guid id, RecoverOperabilityRequest request,
        byte[] expectedVersion, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ScopeVersion))
            throw new InvalidOperationException("Actualice el alcance de la operación antes de cerrar también su seguimiento.");
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            if (item is null) return null;
            await _db.Entry(item).ReloadAsync(ct);
            if (!item.RowVersion.SequenceEqual(expectedVersion))
                throw new ResourceVersionConflictException("El trabajo cambió. Actualice el detalle antes de permitir nuevos cambios y cerrar el seguimiento.");

            // Congelar la misma evidencia que reconoce la persona. El cierre posterior
            // sólo puede incluir los efectos administrativos de esta recuperación.
            var tree = await LoadAdministrativeClosureTreeAsync(item, ct);
            var ids = tree.Select(x => x.Id).ToArray();
            _ = await _db.ExecutionQueueItemResources.IgnoreQueryFilters().AsNoTracking()
                .Where(x => ids.Contains(x.ExecutionQueueItemId)).ToArrayAsync(ct);
            var accessIds = tree.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue)
                .Select(x => x.EntityId!.Value).Distinct().ToArray();
            _ = await _db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking()
                .Where(x => accessIds.Contains(x.Id)).ToArrayAsync(ct);
            _ = await _db.Set<SapRoleWriteAttempt>().IgnoreQueryFilters().AsNoTracking()
                .Where(x => accessIds.Contains(x.AccessRemediationTaskId)).ToArrayAsync(ct);
            var snapshot = (await GovernedOperationSummaryQuery.ForTasksAsync(_db, [item.Id], false, ct)).Single();
            if (snapshot.AdministrativeClosureScopeVersion != request.ScopeVersion)
                throw new ResourceVersionConflictException("El alcance o los resultados derivados cambiaron. Actualice la operación antes de continuar.");
            if (snapshot.Summary.AdministrativeClosure is not null)
                throw new InvalidOperationException("El seguimiento de este resultado ya está cerrado administrativamente.");

            // Ambos comandos participan de esta transacción. Si el cierre rechaza
            // una reserva o verificación, se revierten también retiros y auditoría.
            var recovered = await RecoverOperabilityAsync(id, request with { CloseFollowUp = false }, ct);
            if (recovered is null) return null;
            return await CloseAdministrativeAsync(id, new(recovered.RowVersion,
                recovered.AdministrativeClosureScopeVersion, request.Reason, true), ct);
        }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
    }
}
