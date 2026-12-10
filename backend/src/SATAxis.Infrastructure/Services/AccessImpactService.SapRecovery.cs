using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private async Task<AccessRemediationObservationResult> RecoverSapOutcomeAsync(ExecutionQueueItem owner,
        AccessRemediationTask task, string fingerprint, SapRoleRecoveryApproval approval, CancellationToken ct)
    {
        if (_db.Database.CurrentTransaction is not null || _db.ChangeTracker.HasChanges())
            throw new InvalidOperationException("La recuperación SAP requiere una unidad de trabajo sin cambios pendientes ni transacción abierta.");
        await RequireSapRecoveryOwnerAsync(owner, ct);
        await RequireSapRecoveryApprovalAsync(approval, ct);
        var attempt = await _db.Set<SapRoleWriteAttempt>().AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.PublicId == approval.AttemptId && x.AccessRemediationTaskId == task.Id, ct);
        if (attempt is null || attempt.IsDeleted || attempt.TargetFingerprint != fingerprint)
            throw new InvalidOperationException("El envío SAP no conserva el destino confirmado. El bloqueo permanece vigente.");
        var accountName = await _db.Accounts.AsNoTracking().Where(x => x.Id == task.AccountId)
            .Select(x => x.Username).SingleAsync(ct);
        if (accountName.Trim().ToUpperInvariant() != attempt.AccountName)
            throw new InvalidOperationException("La Cuenta actual no coincide con el nombre del envío SAP. El bloqueo permanece vigente.");
        // Reanudación del mismo trabajo después de confirmar el commit: nunca repetir el envío ni la consulta.
        if (attempt.ResolvedAt.HasValue) return SapRecoveryCommittedResult(task, owner, attempt);

        await using var gate = await SapRoleWriteLock.TryAcquireAsync(_db, attempt.SapClient, attempt.AccountName, ct)
            ?? throw new InvalidOperationException("Otra operación tiene reservada la Cuenta SAP. El bloqueo permanece vigente; solicite la recuperación cuando termine.");
        var connector = await _db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection)
            .SingleAsync(x => x.Id == task.ConnectorId, ct);
        var configurationVersion = await ReadObservationConfigurationVersionAsync(connector.Id, ct);
        if (connector.TechnicalConnection.Type is not (TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana))
            throw new InvalidOperationException("El envío registrado no corresponde a un Conector SAP de roles.");
        var config = await LoadTechnicalConnectionParameterAsync(connector, ct);
        var settings = SapRoleClient.CreateSettings(config);
        settings.Password = "";
        if (settings.Client != attempt.SapClient)
            throw new InvalidOperationException("El mandante SAP cambió. El bloqueo permanece vigente.");
        // RFC fuera de toda transacción de negocio: heartbeat, progreso y cancelación usan otras conexiones.
        var read = await _sapRoleClient.ReadUserRolesAsync(config, attempt.AccountName, ct);
        if (!SapRoleChangePrecondition.IsCompleteRead(read, attempt.AccountName))
            throw new SataxisExecutionException("SAP_RECOVERY_INCOMPLETE_READ",
                "No se obtuvo una lectura completa de roles SAP. El bloqueo permanece vigente. " + read.Message, false,
                resultJson: JsonSerializer.Serialize(new { mode = "SapRoleRecovery", read.ErrorCode, read.TechnicalErrorType, read.Returns }));
        await gate.EnsureHeldAsync(ct);
        var resolution = new SapRoleRecoveryResolution(approval, DateTimeOffset.UtcNow, fingerprint,
            attempt.AccountName, attempt.SapClient, read.Roles);

        return await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            _db.ChangeTracker.Clear();
            // Sólo persistencia corta. No llamar progreso ni realizar RFC dentro de esta transacción.
            var current = await _db.AccessRemediationTasks.FromSqlInterpolated(
                    $"SELECT * FROM sataxis.AccessRemediationTask WITH (UPDLOCK, HOLDLOCK) WHERE Id = {task.Id}")
                .AsNoTracking().IgnoreQueryFilters().SingleAsync(token);
            if (await AccessRemediationObservationTarget.FingerprintAsync(_db, current, token) != fingerprint)
                throw new InvalidOperationException("El destino SAP cambió durante la consulta. El bloqueo permanece vigente.");
            await RequireObservationConfigurationAsync(connector.Id, configurationVersion, token);
            await RequireSapRecoveryApprovalAsync(approval, token);
            var persisted = await _db.Set<SapRoleWriteAttempt>().IgnoreQueryFilters().SingleAsync(x => x.Id == attempt.Id, token);
            if (persisted.IsDeleted || persisted.TargetFingerprint != fingerprint)
                throw new InvalidOperationException("El registro del envío SAP cambió durante la consulta.");
            await _db.ExecutionQueueItems.FromSqlInterpolated(
                    $"SELECT * FROM sataxis.ExecutionQueueItem WITH (UPDLOCK, HOLDLOCK) WHERE Id = {owner.Id}")
                .AsNoTracking().IgnoreQueryFilters().SingleAsync(token);
            await RequireSapRecoveryOwnerAsync(owner, token);
            if (persisted.ResolvedAt.HasValue) return SapRecoveryCommittedResult(current, owner, persisted);
            persisted.ResolvedAt = resolution.ObservedAt;
            persisted.RecoveryExecutionQueueItemId = owner.Id;
            persisted.ResolutionJson = JsonSerializer.Serialize(resolution);
            await _db.SaveChangesAsync(token);
            await _audit.WriteAsync("SapRoleOutcomeResolved", nameof(AccessRemediationTask), current.PublicId,
                newValues: new { AttemptId = persisted.PublicId, ExecutionQueueItemId = owner.PublicId, Resolution = resolution },
                justification: approval.Comment + " Referencia: " + approval.EvidenceReference, cancellationToken: token,
                message: "Se resolvió el bloqueo SAP mediante consulta y confirmación registrada; se conservó el fallo original.", source: "SATAxis.Worker");
            return SapRecoveryCommittedResult(current, owner, persisted);
        }, ct, IsolationLevel.Serializable);
    }

    private async Task RequireSapRecoveryOwnerAsync(ExecutionQueueItem expected, CancellationToken ct)
    {
        var current = await RequireObservationOwnershipAsync(expected.Id, expected.LockedByWorkerName, ct);
        if (current.PublicId != expected.PublicId || current.Attempts != expected.Attempts
            || current.EntityId != expected.EntityId || current.PayloadJson != expected.PayloadJson
            || current.RequestSource != "SapRoleRecovery" || current.LockedUntil <= DateTimeOffset.UtcNow
            || !current.LockedUntil.HasValue)
            throw new ExecutionQueueLeaseLostException(expected.Id, expected.LockedByWorkerName, current.LockedByWorkerName);
        if (current.CancelRequested || current.PauseRequested)
            throw new SataxisExecutionException("SAP_RECOVERY_CONTROL_REQUESTED",
                "Se solicitó detener o pausar la recuperación SAP. El bloqueo permanece vigente.", false);
    }

    private async Task RequireSapRecoveryApprovalAsync(SapRoleRecoveryApproval approval, CancellationToken ct)
    {
        if (approval.AttemptId == Guid.Empty || approval.ConfirmedAt == default || approval.ConfirmedAt > DateTimeOffset.UtcNow
            || string.IsNullOrWhiteSpace(approval.Comment) || approval.Comment.Length < 10 || approval.Comment.Length > 2000
            || string.IsNullOrWhiteSpace(approval.EvidenceReference) || approval.EvidenceReference.Length > 1000
            || !await _db.SysUsers.AnyAsync(x => x.PublicId == approval.ConfirmingSysUserId && x.IsActive, ct))
            throw new InvalidOperationException("La recuperación SAP requiere una confirmación válida de un Usuario del Sistema activo.");
    }

    private static AccessRemediationObservationResult SapRecoveryCommittedResult(AccessRemediationTask task,
        ExecutionQueueItem owner, SapRoleWriteAttempt attempt)
    {
        if (!attempt.ResolvedAt.HasValue || attempt.RecoveryExecutionQueueItemId != owner.Id)
            throw new InvalidOperationException("El envío SAP fue resuelto por otro trabajo. No se modifica su evidencia.");
        return new(task.PublicId, attempt.ResolvedAt.Value, "Verified",
            "Se consultó el estado actual y se resolvió el bloqueo SAP con la confirmación registrada. El fallo original se conserva; cualquier cambio requiere una operación gobernada nueva.", [])
            { Mode = "SapRoleRecovery" };
    }
}
