using SATAxis.Application.Auth;
using System.Data;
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
    internal static SataxisExecutionException RecoveryObservationFailure(Guid taskId, string mode,
        IReadOnlyList<AccessImpactOperationDto> operations, string summary)
    {
        static string Safe(string value) => string.IsNullOrWhiteSpace(value) ? value : ExecutionFailureClassifier.SanitizeMessage(value);
        var safeOperations = operations.Select(operation => operation with {
            Message = Safe(operation.Message), RenderedCommand = Safe(operation.RenderedCommand),
            EvidenceReference = Safe(operation.EvidenceReference)
        }).ToArray();
        var message = ExecutionFailureClassifier.SanitizeMessage(summary + " "
            + string.Join(" ", safeOperations.Select(operation => operation.Message).Distinct(StringComparer.Ordinal)));
        var result = new AccessRemediationObservationResult(taskId, DateTimeOffset.UtcNow, "Failed", message, safeOperations) { Mode = mode };
        return new SataxisExecutionException("ACCESS_REMEDIATION_OBSERVATION_FAILED", message, retryable: false,
            userAction: "Revise el diagnóstico del Conector y vuelva a consultar cuando el destino esté disponible. Se conserva el bloqueo; no se modificó el acceso.",
            resultJson: JsonSerializer.Serialize(result));
    }

    private Task<AccessRemediationObservationResult> ResolveManualFailureAsync(ExecutionQueueItem owner,
        AccessRemediationTask task, string fingerprint, string configurationVersion,
        ManualFailureRecoveryApproval approval, IReadOnlyList<AccessImpactOperationDto> operations, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(approval.Comment) || approval.Comment.Trim().Length < 10
            || approval.Comment.Length > 2000 || string.IsNullOrWhiteSpace(approval.EvidenceReference)
            || approval.EvidenceReference.Length > 1000)
            throw new InvalidOperationException("La resolución no conserva el motivo y la evidencia de finalización manual.");
        if (_db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("El cierre manual debe comenzar después de la lectura externa.");
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await RequireObservationConfigurationAsync(task.ConnectorId!.Value, configurationVersion, ct);
            await RequireObservationOwnershipAsync(owner.Id, owner.LockedByWorkerName, ct);
            var actor = await _db.SysUsers.AsNoTracking().SingleOrDefaultAsync(x =>
                x.PublicId == approval.ActorId && x.IsActive && !x.IsDeleted, ct);
            if (actor is null || !NotificationAccessPolicy.HasTaskPermission(
                    await new NotificationAccessPolicy(_db).RolesAsync(actor.Id, ct), AccessOperationPermissions.Execute))
                throw new UnauthorizedAccessException("El operador ya no tiene permiso para resolver el fallo manual.");
            var currentTask = await _db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id && !x.IsDeleted, ct);
            if (Convert.ToBase64String(currentTask.RowVersion) != approval.TaskRowVersion
                || await AccessRemediationObservationTarget.FingerprintAsync(_db, currentTask, ct) != fingerprint)
                throw new InvalidOperationException("La tarea o su destino cambiaron después de la confirmación. Solicite una resolución nueva.");
            await ManualFailureRecoveryPolicy.RequireAsync(_db, currentTask, ct);
            if (await AccessRemediationProcessingQuery.ForTasks(_db, [task.Id]).AnyAsync(x => x.Id != owner.Id
                    && (x.Status == "Running" || x.Status == "Queued" || x.Status == "Scheduled"
                        || x.Status == "Paused" || x.Status == "Retry"), ct))
                throw new InvalidOperationException("La tarea tiene otro trabajo activo. Se conserva el fallo manual.");

            // Cierre administrativo: conservar el resultado, comentario, actor y fecha
            // de la verificación negativa. No marcar acceso aplicado ni remediar el hallazgo.
            currentTask.Status = AccessRemediationStatuses.Closed;
            var result = new AccessRemediationObservationResult(task.PublicId, DateTimeOffset.UtcNow, "Verified",
                "Fallo manual cerrado con confirmación del operador y consulta del Conector. El resultado negativo se conserva; una nueva decisión requiere gobierno vigente.", operations)
                { Mode = "ManualFailureRecovery" };
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync("RemediationManualFailureResolved", nameof(AccessRemediationTask), task.PublicId,
                newValues: new { ObservationId = owner.PublicId, approval.ActorId, approval.Comment,
                    approval.EvidenceReference, TargetFingerprint = fingerprint, PreviousStatus = "Failed", Status = "Closed", result.Operations },
                justification: approval.Comment, cancellationToken: ct,
                message: result.Message, sysUserPublicIdOverride: actor.PublicId, usernameOverride: actor.Username);
            // La misma transacción cerca el lease y el intento. Si el Worker perdió
            // autoridad, también se revierten el cierre y su auditoría.
            // El heartbeat renueva RowVersion en otra conexión. Tomar el bloqueo
            // vigente y recargar la entidad seguida, como en la recuperación externa.
            var fenced = await _db.ExecutionQueueItems.IgnoreQueryFilters().Where(x => x.Id == owner.Id && !x.IsDeleted
                    && x.Status == ExecutionQueueStatuses.Running && x.Attempts == owner.Attempts
                    && x.LockedByWorkerName == owner.LockedByWorkerName && x.LockedUntil > DateTimeOffset.UtcNow
                    && !x.CancelRequested && !x.PauseRequested)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.LastProgressAt, result.ObservedAt), ct);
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
