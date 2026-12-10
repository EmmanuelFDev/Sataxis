using SATAxis.Application.Auth;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Infrastructure.Operations;
using SATAxis.Application.Common;

namespace SATAxis.Infrastructure.Services;

public sealed class AccessRemediationObservationService(
    SataxisDbContext db, IExecutionQueueService queue, IAuditWriter audit,
    ICurrentSysUserService? currentSysUser = null) : IAccessRemediationObservationService
{
    private static readonly string[] ActiveStatuses =
    [ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Running,
        ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Paused];

    public async Task<ExecutionQueueItemDto?> QueueForExecutionAsync(Guid executionId, string comment, CancellationToken cancellationToken = default)
    {
        var original = await db.ExecutionQueueItems.AsNoTracking()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.PublicId == executionId, cancellationToken);
        if (original is null) return null;
        if (original.JobType != ExecutionQueueTypes.AccessRemediationExecution || original.Status != ExecutionQueueStatuses.Failed
            || original.EntityType != nameof(AccessRemediationTask) || !original.EntityId.HasValue)
            throw new InvalidOperationException("La consulta requiere una ejecución fallida de una operación de acceso.");
        var taskId = await db.AccessRemediationTasks.AsNoTracking()
            .Where(x => !x.IsDeleted && x.Id == original.EntityId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(cancellationToken);
        return taskId.HasValue ? await QueueCoreAsync(taskId.Value, original.Id, comment, cancellationToken) : null;
    }

    public Task<ExecutionQueueItemDto?> QueueAsync(Guid taskId, string comment, CancellationToken cancellationToken = default)
        => QueueCoreAsync(taskId, null, comment, cancellationToken);

    public Task<ExecutionQueueItemDto?> QueueManualFailureRecoveryAsync(Guid taskId, ManualFailureRecoveryRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.ManualExecutionFinished || string.IsNullOrWhiteSpace(request.Comment)
            || request.Comment.Length > 4000
            || string.IsNullOrWhiteSpace(request.EvidenceReference) || request.EvidenceReference.Length > 1000)
            throw new InvalidOperationException("Confirme que la ejecución manual terminó e indique el motivo y su evidencia.");
        return QueueCoreAsync(taskId, null, request.Comment, cancellationToken, manualRecovery: request);
    }

    public async Task<ExecutionQueueItemDto?> QueueExternalOutcomeRecoveryAsync(Guid executionId, ResolveExternalOutcomeRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.RemoteExecutionFinished || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 4000
            || string.IsNullOrWhiteSpace(request.EvidenceReference) || request.EvidenceReference.Length > 1000)
            throw new InvalidOperationException("Confirme que la ejecución externa anterior terminó e indique el motivo y su evidencia. Una espera o una lectura no prueban que terminó.");
        if (!(await GovernedOperationPermissions.LoadAsync(db, currentSysUser, cancellationToken)).WorkerKeys.Contains(WorkerPermissions.ResolveOutcome)
            || currentSysUser?.SysUserPublicId is not { } actor)
            throw new UnauthorizedAccessException("No tiene permiso para resolver el resultado externo.");
        return await SataxisEfTransaction.ExecuteAsync<ExecutionQueueItemDto?>(db, async ct =>
        {
            var original = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                .SingleOrDefaultAsync(x => x.PublicId == executionId && !x.IsDeleted, ct);
            if (original is null) return null;
            if (original.JobType != ExecutionQueueTypes.AccessRemediationExecution || original.Status != ExecutionQueueStatuses.Failed
                || original.EntityType != nameof(AccessRemediationTask) || !original.EntityId.HasValue
                || ExternalOutcomeRecoveryMetadata.Read(original.ResultJson, original.PublicId) is not null)
                throw new InvalidOperationException("El trabajo no conserva una reserva de acceso fallida para resolver.");
            if (Convert.ToBase64String(original.RowVersion) != request.RowVersion)
                throw new ResourceVersionConflictException("El trabajo cambió. Actualice su detalle antes de resolver la reserva.");
            if (await db.Set<SapRoleWriteAttempt>().AnyAsync(x => x.AccessRemediationTaskId == original.EntityId && x.ResolvedAt == null, ct))
                throw new InvalidOperationException("El envío SAP debe resolverse desde su recuperación específica, que consulta la lista completa de roles.");
            var taskId = await db.AccessRemediationTasks.Where(x => x.Id == original.EntityId && !x.IsDeleted)
                .Select(x => x.PublicId).SingleAsync(ct);
            var approval = new ExternalOutcomeRecoveryApproval(original.PublicId, request.RowVersion, actor, DateTimeOffset.UtcNow,
                request.Reason.Trim(), request.EvidenceReference.Trim());
            return await QueueCoreAsync(taskId, original.Id, request.Reason, ct, externalRecovery: approval);
        }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
    }

    public Task<ExecutionQueueBulkActionResultDto> QueueForExecutionsAsync(
        IReadOnlyList<Guid>? executionIds,
        string comment,
        CancellationToken cancellationToken = default)
    {
        var ids = ExecutionQueueService.ValidateBulkIds(executionIds);
        if (string.IsNullOrWhiteSpace(comment))
            throw new InvalidOperationException("Debe indicar el motivo de la consulta sin modificaciones.");

        return SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var originals = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .Where(item => !item.IsDeleted && ids.Contains(item.PublicId))
                .ToListAsync(ct);
            if (originals.Count != ids.Length)
                throw new InvalidOperationException(
                    "Uno o más trabajos seleccionados no existen o fueron eliminados. No se aplicó ninguna acción.");

            var originalsByPublicId = originals.ToDictionary(item => item.PublicId);
            foreach (var id in ids)
            {
                var original = originalsByPublicId[id];
                if (original.JobType != ExecutionQueueTypes.AccessRemediationExecution
                    || original.Status != ExecutionQueueStatuses.Failed
                    || original.EntityType != nameof(AccessRemediationTask)
                    || !original.EntityId.HasValue)
                    throw new InvalidOperationException(
                        $"El trabajo con ID público: {original.PublicId} no admite una consulta sin modificaciones. No se aplicó ninguna acción.");
            }

            var queued = new List<ExecutionQueueItemDto>(ids.Length);
            foreach (var id in ids)
            {
                try
                {
                    queued.Add(await QueueForExecutionAsync(id, comment.Trim(), ct)
                        ?? throw new InvalidOperationException("No se encontró la tarea de acceso relacionada."));
                }
                catch (InvalidOperationException exception)
                {
                    throw new InvalidOperationException(
                        $"El trabajo con ID público: {id} no admite una consulta sin modificaciones: {exception.Message}", exception);
                }
            }
            return new ExecutionQueueBulkActionResultDto(queued.Count, queued);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<ExecutionQueueItemDto?> QueueSapRecoveryAsync(Guid taskId, SapRoleRecoveryRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.RemoteExecutionFinished || request.AttemptId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.Comment) || request.Comment.Length > 4000
            || string.IsNullOrWhiteSpace(request.EvidenceReference) || request.EvidenceReference.Length > 1000)
            throw new InvalidOperationException("Confirme que la llamada SAP anterior terminó e indique el motivo y la referencia de esa comprobación. Una espera o una lectura de roles no prueban su finalización.");
        if (currentSysUser?.SysUserPublicId is not { } actor
            || !await db.SysUsers.AnyAsync(x => x.PublicId == actor && x.IsActive, cancellationToken))
            throw new UnauthorizedAccessException("Se requiere un Usuario del Sistema autenticado y activo para resolver el resultado SAP.");
        return await QueueCoreAsync(taskId, null, request.Comment, cancellationToken,
            new(request.AttemptId, actor, DateTimeOffset.UtcNow, request.Comment.Trim(), request.EvidenceReference.Trim()));
    }

    private Task<ExecutionQueueItemDto?> QueueCoreAsync(Guid taskId, long? originalId, string comment, CancellationToken cancellationToken,
        SapRoleRecoveryApproval? recovery = null, ExternalOutcomeRecoveryApproval? externalRecovery = null,
        ManualFailureRecoveryRequest? manualRecovery = null)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new InvalidOperationException("Debe indicar el motivo de la consulta sin modificaciones.");
        return SataxisEfTransaction.ExecuteAsync<ExecutionQueueItemDto?>(db, async ct =>
        {
            var task = await db.AccessRemediationTasks.AsNoTracking().SingleOrDefaultAsync(x => !x.IsDeleted && x.PublicId == taskId, ct);
            if (task is null) return null;
            ManualFailureRecoveryApproval? manualApproval = null;
            if (manualRecovery is not null)
            {
                if (!(await GovernedOperationPermissions.LoadAsync(db, currentSysUser, ct)).ExecuteAccess
                    || currentSysUser?.SysUserPublicId is not { } actor)
                    throw new UnauthorizedAccessException("Se requiere un operador de acceso vigente para resolver el fallo manual.");
                await ManualFailureRecoveryPolicy.RequireAsync(db, task, ct);
                manualApproval = new(actor, Convert.ToBase64String(task.RowVersion),
                    manualRecovery.Comment.Trim(), manualRecovery.EvidenceReference.Trim());
            }
            var fingerprint = await AccessRemediationObservationTarget.FingerprintAsync(db, task, ct);
            if (recovery is not null)
            {
                var attempt = await db.Set<SapRoleWriteAttempt>().AsNoTracking().SingleOrDefaultAsync(x =>
                    x.PublicId == recovery.AttemptId && x.AccessRemediationTaskId == task.Id && x.ResolvedAt == null, ct);
                if (attempt is null || attempt.TargetFingerprint != fingerprint)
                    throw new InvalidOperationException("El envío SAP ya fue resuelto o cambió su objetivo. No se puede levantar el bloqueo con esta confirmación.");
            }
            var related = db.ExecutionQueueItems.AsNoTracking().Where(x => !x.IsDeleted
                && x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id);
            if (await related.AnyAsync(x => ActiveStatuses.Contains(x.Status), ct))
                throw new InvalidOperationException("La operación ya tiene un trabajo activo. Espere su resultado antes de consultar.");
            var original = await related.Where(x => x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    && x.Status == ExecutionQueueStatuses.Failed && (!originalId.HasValue || x.Id == originalId))
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            var item = await queue.EnqueueAsync(new EnqueueExecutionRequest(
                ExecutionQueueTypes.AccessRemediationObservation,
                PayloadJson: JsonSerializer.Serialize(new { targetFingerprint = fingerprint, comment = comment.Trim(), sapRecovery = recovery, externalRecovery, manualRecovery = manualApproval }),
                RequestSource: manualApproval is not null ? "ManualFailureRecovery" : externalRecovery is not null ? "ExternalOutcomeRecovery" : recovery is null ? "AccessRemediationObservation" : "SapRoleRecovery", EntityType: nameof(AccessRemediationTask),
                InternalEntityId: task.Id, InternalParentExecutionQueueItemId: original?.Id), ct);
            await audit.WriteCapturedOperationReasonAsync(manualApproval is not null ? "RemediationManualFailureRecoveryQueued" : externalRecovery is not null ? "RemediationExternalOutcomeRecoveryQueued" : recovery is null ? "RemediationObservationQueued" : "RemediationSapRecoveryQueued", nameof(AccessRemediationTask), task.PublicId,
                newValues: new { ExecutionQueueItemId = item.PublicId, OriginalExecutionQueueItemId = original?.PublicId, Recovery = recovery, ExternalRecovery = externalRecovery, ManualRecovery = manualApproval },
                justification: comment.Trim(), required: true, cancellationToken: ct,
                message: recovery is null ? null : "Se solicitó la recuperación de un resultado SAP incierto mediante consulta del Worker.");
            return item;
        }, cancellationToken, IsolationLevel.Serializable);
    }
}
