using SATAxis.Application.Auth;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private async Task<AccessRemediationObservationResult> ResolveExternalOutcomeAsync(ExecutionQueueItem owner,
        AccessRemediationTask task, string fingerprint, string configurationVersion,
        ExternalOutcomeRecoveryApproval approval, bool present, CancellationToken cancellationToken)
    {
        // La consulta externa ya terminó. Sólo se publica su evidencia: nunca se
        // ejecuta una escritura externa ni se convierte el intento original en éxito.
        if (_db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("La resolución debe comenzar después de la lectura externa, fuera de una transacción de negocio.");
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await RequireObservationConfigurationAsync(task.ConnectorId!.Value, configurationVersion, ct);
            var actorId = await _db.SysUsers.AsNoTracking().Where(x => x.PublicId == approval.ReviewedBySysUserId && x.IsActive && !x.IsDeleted)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
            if (!actorId.HasValue || !NotificationAccessPolicy.HasTaskPermission(
                    await new NotificationAccessPolicy(_db).RolesAsync(actorId.Value, ct), WorkerPermissions.ResolveOutcome))
                throw new InvalidOperationException("La persona que solicitó resolver la reserva ya no tiene permiso para resolver el resultado externo.");
            var currentTask = await _db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == task.Id && !x.IsDeleted, ct);
            if (await AccessRemediationObservationTarget.FingerprintAsync(_db, currentTask, ct) != fingerprint)
                throw new InvalidOperationException("El objetivo cambió después de la lectura. Se conserva la reserva; solicite una consulta nueva.");
            if (await _db.Set<SapRoleWriteAttempt>().AnyAsync(x => x.AccessRemediationTaskId == task.Id && x.ResolvedAt == null, ct))
                throw new InvalidOperationException("La reserva SAP requiere su recuperación específica.");
            var original = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleOrDefaultAsync(x =>
                x.PublicId == approval.OriginalExecutionQueueItemId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("El intento fallido ya no está disponible.");
            if (original.EntityType != nameof(AccessRemediationTask) || original.EntityId != task.Id
                || original.JobType != ExecutionQueueTypes.AccessRemediationExecution || original.Status != ExecutionQueueStatuses.Failed
                || owner.ParentExecutionQueueItemId != original.Id)
                throw new InvalidOperationException("La confirmación no corresponde al intento fallido de esta Cuenta y acceso.");
            if (Convert.ToBase64String(original.RowVersion) != approval.OriginalRowVersion)
                throw new ResourceVersionConflictException("El intento cambió mientras se consultaba. Se conserva la reserva.");
            var resources = await _db.ExecutionQueueItemResources.IgnoreQueryFilters()
                .Where(x => x.ExecutionQueueItemId == original.Id && !x.IsDeleted).ToListAsync(ct);
            await ExecutionQueueResourceRegistration.AcquireAsync(_db, resources.Select(x => x.ResourceKey), ct);
            var info = new ExternalOutcomeRecoveryInfo(1, original.PublicId, owner.PublicId, approval.ReviewedBySysUserId,
                DateTimeOffset.UtcNow, fingerprint, present, approval.Reason, approval.EvidenceReference);
            original.ResultJson = ExternalOutcomeRecoveryMetadata.Record(original.ResultJson, info);
            foreach (var resource in resources) resource.IsDeleted = true;
            await _audit.WriteAsync("ExternalOutcomeReservationResolved", nameof(AccessRemediationTask), task.PublicId,
                newValues: info, justification: approval.Reason, cancellationToken: ct,
                message: "Se consultó el destino y se resolvió su reserva con evidencia de finalización externa. El intento y la tarea fallidos se conservaron; cualquier escritura requiere una operación gobernada nueva.");
            var result = new AccessRemediationObservationResult(task.PublicId, info.ReviewedAt, "Verified",
                "Reserva resuelta con consulta y evidencia de finalización externa. El fallo histórico se conserva; cualquier escritura requiere una operación gobernada nueva.", [])
                { Mode = "ExternalOutcomeRecovery" };
            // Última escritura: cercar el intento del observador y confirmar su
            // resultado junto con la reserva. No se espera ningún callback independiente.
            // El progreso y el heartbeat cambian RowVersion sin cambiar de intento.
            // Cercar por autoridad vigente y recargar bajo ese bloqueo, sin reutilizar
            // la versión que pudo quedar seguida desde el inicio del handler.
            var fenced = await _db.ExecutionQueueItems.IgnoreQueryFilters().Where(x => x.Id == owner.Id && !x.IsDeleted
                    && x.Status == ExecutionQueueStatuses.Running && x.Attempts == owner.Attempts
                    && x.LockedByWorkerName == owner.LockedByWorkerName && x.LockedUntil > DateTimeOffset.UtcNow
                    && !x.CancelRequested && !x.PauseRequested)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.LastProgressAt, info.ReviewedAt), ct);
            if (fenced != 1) throw new ExecutionQueueLeaseLostException(owner.Id, owner.LockedByWorkerName, "");
            var trackedOwner = _db.ChangeTracker.Entries<ExecutionQueueItem>().SingleOrDefault(x => x.Entity.Id == owner.Id);
            if (trackedOwner is not null) await trackedOwner.ReloadAsync(ct);
            await new ExecutionQueueService(_db, audit: _audit,
                recipientAccess: _applicationConnectorAccountRecipientAccess is { } recipients ? () => recipients : null)
                .CompleteOwnedByInternalIdAsync(owner.Id, owner.LockedByWorkerName,
                new(true, JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web)))
                    { ExpectedAttempt = owner.Attempts }, ct);
            return result;
        }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
    }
}
