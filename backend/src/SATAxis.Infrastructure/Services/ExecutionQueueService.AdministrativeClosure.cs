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

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    public async Task<ExecutionQueueItemDto?> CloseAdministrativeAsync(Guid id, CloseAdministrativeRequest request,
        CancellationToken cancellationToken = default)
    {
        var reason = request.Reason?.Trim() ?? "";
        if (reason.Length is < 1 or > 4000 || !request.AcknowledgeUnchangedOutcome || string.IsNullOrWhiteSpace(request.ScopeVersion))
            throw new InvalidOperationException("Indique un motivo y confirme el cierre del seguimiento sin modificar los resultados técnicos.");
        byte[] version;
        try { version = Convert.FromBase64String(request.RowVersion ?? ""); }
        catch (FormatException) { throw new InvalidOperationException("La versión del trabajo no es válida. Actualice el detalle."); }
        var permissions = await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, cancellationToken);
        if (!permissions.WorkerKeys.Contains(WorkerPermissions.CloseAdministrative)) throw new UnauthorizedAccessException("No tiene permiso para cerrar el seguimiento de esta operación.");
        var actor = await _db.SysUsers.AsNoTracking().Where(x => !x.IsDeleted && x.IsActive
                && (_currentSysUser!.SysUserPublicId.HasValue ? x.PublicId == _currentSysUser.SysUserPublicId : x.Id == _currentSysUser.SysUserId))
            .Select(x => x.PublicId).SingleAsync(cancellationToken);

        var found = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            if (item is null) return false;
            await _db.Entry(item).ReloadAsync(ct);
            if (!item.RowVersion.SequenceEqual(version)) throw new ResourceVersionConflictException("El trabajo cambió. Actualice el detalle antes de cerrar el seguimiento.");

            // Lecturas serializables: congelan también el rango de hijos. No usar READCOMMITTED
            // aquí: un reintento o un hijo nuevo no puede quedar incluido sin revisión del administrador.
            var tree = await LoadAdministrativeClosureTreeAsync(item, ct);
            if (tree.Any(x => !GovernedOperationSummaryFactory.IsTerminalStatus(x.Status)
                    || !string.IsNullOrEmpty(x.LockedByWorkerName) && x.LockedUntil > DateTimeOffset.UtcNow))
                throw new InvalidOperationException("Hay trabajos activos o pendientes. Termine su resolución antes del cierre administrativo.");
            if (!tree.Any(x => x.Status == ExecutionQueueStatuses.Failed))
                throw new InvalidOperationException("La operación no conserva trabajos fallidos que requieran cierre administrativo.");
            if (tree.Any(x => x.Status == ExecutionQueueStatuses.Failed
                    && (x.EntitySequence.HasValue || GovernedExecutionQueueJobTypes.Contains(x.JobType) || x.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation)
                    && !OperationalRecoveryMetadata.IsRecovered(x.ResultJson, x.PublicId)))
                throw new InvalidOperationException("Primero permita nuevos cambios sobre las propuestas fallidas. El cierre administrativo no retira propuestas ni libera reservas.");
            var failedIds = tree.Where(x => x.Status == ExecutionQueueStatuses.Failed).Select(x => x.Id).ToArray();
            var failedById = tree.Where(x => x.Status == ExecutionQueueStatuses.Failed).ToDictionary(x => x.Id);
            var preDispatchEvidence = await AccessPreDispatchEvidenceQuery.ForItemsAsync(_db, failedById.Values.ToArray(), ct);
            var failedResources = await _db.ExecutionQueueItemResources.IgnoreQueryFilters()
                .Where(x => failedIds.Contains(x.ExecutionQueueItemId) && !x.IsDeleted)
                .Select(x => new { x.ExecutionQueueItemId, x.ResourceKey }).ToArrayAsync(ct);
            if (failedResources.Any(resource => !AdministrativeClosureReservationPolicy.CanRetain(
                    failedById[resource.ExecutionQueueItemId].JobType, failedById[resource.ExecutionQueueItemId].ResultJson, resource.ResourceKey,
                    preDispatchEvidence.TryGetValue(resource.ExecutionQueueItemId, out var confirmed) ? confirmed : null)))
                throw new InvalidOperationException(AdministrativeClosureReservationPolicy.BlockReason);
            if (tree.Any(x => x.Status == ExecutionQueueStatuses.Failed && ExecutionQueueOperationLabels.UsesAccessTask(x.JobType)
                    && AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(x.Attempts, x.ResultJson)))
                throw new InvalidOperationException("Hay resultados externos inciertos. Resuelva su evidencia antes del cierre administrativo.");
            var accessIds = tree.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue).Select(x => x.EntityId!.Value).Distinct().ToArray();
            if (await _db.Set<SapRoleWriteAttempt>().IgnoreQueryFilters().AnyAsync(x => accessIds.Contains(x.AccessRemediationTaskId) && x.ResolvedAt == null, ct)
                || await _db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => accessIds.Contains(x.Id) && !x.IsDeleted
                    && x.Status != AccessRemediationStatuses.Failed && x.Status != AccessRemediationStatuses.Verified
                    && x.Status != AccessRemediationStatuses.Closed && x.Status != AccessRemediationStatuses.Cancelled
                    && x.Status != AccessRemediationStatuses.Rejected, ct))
                throw new InvalidOperationException("Hay accesos pendientes de ejecución o verificación. Resuélvalos antes del cierre administrativo.");

            var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(_db, tree.Select(x => x.Id).ToArray(), false, ct);
            var selected = snapshots.Single(x => x.Task.Id == item.Id);
            if (selected.AdministrativeClosureScopeVersion != request.ScopeVersion)
                throw new ResourceVersionConflictException("El alcance o los resultados derivados cambiaron. Actualice y revise la operación antes de cerrar.");
            if (selected.Summary.AdministrativeClosure is not null)
                throw new InvalidOperationException("El seguimiento de este resultado ya está cerrado administrativamente.");
            var now = DateTimeOffset.UtcNow;
            foreach (var snapshot in snapshots.Where(x => x.Outcome == ExecutionQueueStatuses.Failed && x.Summary.AdministrativeClosure is null))
            {
                var task = tree.Single(x => x.Id == snapshot.Task.Id);
                var decision = new AdministrativeClosureInfo(1, task.PublicId, actor, now, reason,
                    snapshot.AdministrativeClosureScopeVersion, snapshot.Summary.ChildSummary.Failed + (task.Status == ExecutionQueueStatuses.Failed ? 1 : 0));
                var beforeResult = task.ResultJson;
                task.ResultJson = AdministrativeClosureMetadata.Record(beforeResult, decision);
                _db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog { ExecutionQueueItemId = task.Id,
                    Timestamp = now, Message = "Seguimiento cerrado administrativamente. Se conservan el fallo y la evidencia; no se repitieron accesos.",
                    DetailsJson = JsonSerializer.Serialize(new { Closure = decision, ResultBeforeClosure = beforeResult }) });
                if (_audit is not null)
                    await _audit.WriteAsync("ExecutionAdministrativeClosed", nameof(ExecutionQueueItem), task.PublicId,
                        newValues: decision, justification: reason, cancellationToken: ct,
                        message: "Se cerró el seguimiento administrativo sin cambiar el resultado técnico ni ejecutar accesos.");
                // Sólo comunicación de estado; no encola, no completa y no publica otro aviso de negocio.
                RecordProgressNotification(task);
            }
            await _db.SaveChangesAsync(ct);
            return true;
        }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
        return found ? await GetAsync(id, cancellationToken) : null;
    }

    private async Task<List<ExecutionQueueItem>> LoadAdministrativeClosureTreeAsync(ExecutionQueueItem item, CancellationToken ct)
    {
        var tree = new List<ExecutionQueueItem> { item };
        var known = new HashSet<long> { item.Id };
        var frontier = new[] { item.Id };
        while (true)
        {
            while (frontier.Length > 0)
            {
                var children = await _db.ExecutionQueueItems.IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.ParentExecutionQueueItemId.HasValue && frontier.Contains(x.ParentExecutionQueueItemId.Value))
                    .ToListAsync(ct);
                foreach (var child in children) await _db.Entry(child).ReloadAsync(ct);
                var added = children.Where(x => known.Add(x.Id)).ToArray();
                tree.AddRange(added); frontier = added.Select(x => x.Id).ToArray();
            }
            var retries = await ExecutionQueueFollowUpScopeQuery.DetachedRetriesAsync(_db, known.ToArray(), ct);
            if (retries.Count == 0) break;
            var retryIds = retries.Select(row => row.Item.Id).Where(known.Add).ToArray();
            var tracked = await _db.ExecutionQueueItems.IgnoreQueryFilters().Where(row => retryIds.Contains(row.Id)).ToArrayAsync(ct);
            foreach (var retry in tracked) await _db.Entry(retry).ReloadAsync(ct);
            tree.AddRange(tracked);
            frontier = retryIds;
        }
        return tree;
    }
}
