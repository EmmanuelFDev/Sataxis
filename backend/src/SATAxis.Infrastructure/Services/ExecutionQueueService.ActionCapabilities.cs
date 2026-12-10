using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private const string MissingModelApprovals = "El cambio completo requiere que todos sus flujos estén aprobados. Continúe desde la tarea de cambio de modelo.";

    private async Task<List<ExecutionQueueItemDto>> WithActionCapabilitiesAsync(IReadOnlyList<ExecutionQueueItem> items,
        List<ExecutionQueueItemDto> rows, CancellationToken ct, IReadOnlyDictionary<long, string?>? resumeBlocks = null,
        IReadOnlySet<long>? busyAccessJobs = null, IReadOnlyDictionary<long, FrozenIdempotentReplayEvidence>? frozenRetryEvidence = null)
    {
        // El publicador SignalR no representa a una persona. Las capacidades sólo
        // viajan en la consulta autenticada; nunca se comparten entre usuarios.
        if (_currentSysUser is null || (!_currentSysUser.SysUserPublicId.HasValue && !_currentSysUser.SysUserId.HasValue))
            return rows;
        var permissions = await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, ct);
        bool Can(string key) => permissions.WorkerKeys.Contains(key);
        OperationActionCapabilityDto WithPermission(string key, OperationActionCapabilityDto capability)
            => Can(key) ? capability : new(false);
        var ids = items.Select(x => x.PublicId).ToArray();
        var flows = await _db.ApprovalWorkflows.AsNoTracking()
            .Where(x => x.SourceType == "Model" && ids.Contains(x.SourceId) && x.IsCurrent).ToListAsync(ct);
        var bySource = flows.GroupBy(x => x.SourceId).ToDictionary(x => x.Key, x => x.ToArray());
        var accessIds = items.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue)
            .Select(x => x.EntityId!.Value).Distinct().ToArray();
        var sapBlocked = (await _db.Set<SapRoleWriteAttempt>().AsNoTracking()
            .Where(x => accessIds.Contains(x.AccessRemediationTaskId) && x.ResolvedAt == null)
            .Select(x => x.AccessRemediationTaskId).ToArrayAsync(ct)).ToHashSet();
        var closureIds = items.Where(x => x.RequestSource != ReportViewContracts.RequestSource
            && GovernedOperationSummaryFactory.IsTerminalStatus(x.Status)).Select(x => x.Id).ToArray();
        var closureSnapshots = (await GovernedOperationSummaryQuery.ForTasksAsync(_db, closureIds, false, ct)).ToDictionary(x => x.Task.Id);
        var synchronizationDependencies = await AccessSynchronizationDependencyQuery.ForTasksAsync(_db, accessIds, ct);
        var changedQueryDestinations = await AccessSynchronizationDependencyQuery.ChangedQueryDestinationsAsync(_db, accessIds, ct);
        for (var index = 0; index < rows.Count; index++)
        {
            var item = items[index];
            var prerequisites = item.EntityType == nameof(AccessRemediationTask)
                ? AccessSynchronizationDependencyQuery.ForExecution(synchronizationDependencies.GetValueOrDefault(item.EntityId ?? 0) ?? [], item.ParentExecutionQueueItemId)
                : [];
            rows[index] = rows[index] with { SynchronizationPrerequisites = permissions.CanReadChangeTasks
                ? AccessSynchronizationDependencyQuery.ToPublic(prerequisites) : [] };
            var closureSnapshot = closureSnapshots.GetValueOrDefault(item.Id);
            if (closureSnapshot is not null) rows[index] = rows[index] with {
                AdministrativeClosure = closureSnapshot.Summary.AdministrativeClosure,
                AdministrativeClosureScopeVersion = closureSnapshot.AdministrativeClosureScopeVersion };
            var closeCandidate = Can(WorkerPermissions.CloseAdministrative) && closureSnapshot is not null
                && closureSnapshot.Outcome == ExecutionQueueStatuses.Failed && closureSnapshot.Summary.AdministrativeClosure is null;
            var closeBlock = closureSnapshot?.NotificationPending == true
                || closureSnapshot?.Summary.ChildSummary.Active > 0 || closureSnapshot?.Summary.ChildSummary.VerificationPending > 0
                ? "Resuelva los trabajos y verificaciones pendientes antes de cerrar el seguimiento."
                : closureSnapshot?.AdministrativeClosureBlockReason ?? "";
            var currentFlows = bySource.GetValueOrDefault(item.PublicId) ?? [];
            var governed = GovernedExecutionQueueJobTypes.Contains(item.JobType) || currentFlows.Length > 0;
            string? approvalBlock = null;
            if (governed)
            {
                try { if (!ModelChangeApprovalGate.IsSatisfied(item, currentFlows)) approvalBlock = MissingModelApprovals; }
                catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException)
                { approvalBlock = "No se pudo validar la propuesta de cambio; actualice su definición antes de ejecutar."; }
            }
            var expirationBlock = AccessChangeTaskApplicationService.ResolveExpirationExecutionTimeBlockReason(item, DateTimeOffset.UtcNow);
            var schedulingBlock = AccessChangeTaskApplicationService.ResolveExpirationExecutionTimeBlockReason(item, DateTimeOffset.UtcNow, allowFutureScheduling: true);
            // Reanudar sólo retira una pausa y conserva AvailableAt; la fecha de vencimiento
            // bloquea un reintento anticipado, no la recuperación de su programación.
            var actionRow = frozenRetryEvidence?.GetValueOrDefault(item.Id) is { } frozen
                ? rows[index] with { ResultJson = frozen.QueueResult } : rows[index];
            if (item.Status == ExecutionQueueStatuses.Failed && !ExecutionQueueCompletionCheckpoint.Contains(actionRow.ResultJson)
                && item.EntityId.HasValue && string.IsNullOrWhiteSpace(actionRow.RetryBlockReason))
                actionRow = actionRow with { RelatedTaskRetryBlockReason = item.EntityType == nameof(AccessRemediationTask)
                    ? changedQueryDestinations.GetValueOrDefault(item.EntityId.Value) ?? AccessSynchronizationDependencyQuery.RetryBlockReason(prerequisites) : null };
            rows[index] = rows[index] with { RelatedTaskRetryBlockReason = actionRow.RelatedTaskRetryBlockReason };
            var capabilities = ExecutionQueueActionPolicy.Evaluate(actionRow, true,
                approvalBlock, resumeBlocks?.GetValueOrDefault(item.Id) ?? schedulingBlock, busyAccessJobs?.Contains(item.Id) == true, expirationBlock);
            var recoverCandidate = Can(WorkerPermissions.RecoverOperability) && rows[index].AdministrativeClosure is null && CanRecoverModelOperability(item)
                && (item.Status == ExecutionQueueStatuses.Failed || rows[index].ChildSummary?.Failed > 0);
            var canResolveOutcome = Can(WorkerPermissions.ResolveOutcome);
            var activeChildren = rows[index].ChildSummary is { } children && children.Running > 0;
            rows[index] = rows[index] with { ActionCapabilities = capabilities with
            {
                CanPause = WithPermission(WorkerPermissions.Pause, capabilities.CanPause),
                CanResume = WithPermission(WorkerPermissions.Resume, capabilities.CanResume),
                CanRetry = WithPermission(WorkerPermissions.Retry, capabilities.CanRetry),
                CanCancel = WithPermission(WorkerPermissions.Cancel, capabilities.CanCancel),
                CanObserve = WithPermission(WorkerPermissions.Observe, capabilities.CanObserve),
                CanCloseAdministrative = new(closeCandidate && !recoverCandidate && closeBlock.Length == 0, closeBlock, closeCandidate && !recoverCandidate),
                CanRecoverOperability = new(recoverCandidate && !activeChildren,
                    activeChildren ? "Espere a que terminen los trabajos en ejecución." : "",
                    recoverCandidate),
                CanResolveExternalOutcome = new(canResolveOutcome && capabilities.CanObserve.Allowed
                    && rows[index].ExternalOutcomeRecovery is null && item.EntityId.HasValue && !sapBlocked.Contains(item.EntityId.Value)
                    && AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(item.Attempts, item.ResultJson), capabilities.CanObserve.BlockReason,
                    canResolveOutcome && capabilities.CanObserve.Visible && rows[index].ExternalOutcomeRecovery is null
                    && item.EntityId.HasValue && !sapBlocked.Contains(item.EntityId.Value)
                    && AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(item.Attempts, item.ResultJson))
            } };
        }
        return rows;
    }

    private async Task RequireQueueActionAsync(ExecutionQueueItem item, string action, CancellationToken ct, string? retryResult = null)
    {
        // No cargar la proyección de la grilla dentro de una transacción de control:
        // sus consultas de cola podrían retener bloqueos que necesita el heartbeat.
        var executionBlock = action == "resume" ? await ResolveQueueResumeBlockReasonAsync(item, ct)
            : action == "retry" ? await ResolveQueueExecutionBlockReasonAsync(item, false, ct) : null;
        var row = ToDto(item);
        if (action == "cancel" && item.Status == ExecutionQueueStatuses.Failed && ReadCompletion(item) is null
            && item.JobType is (ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission))
        {
            var taskId = ResolveAccessRemediationTaskId(item);
            var task = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            if (await ReadVerifiedCompletionAsync(item, task, ct) is { } completion)
                row = row with { ResultJson = ExecutionQueueCompletionCheckpoint.Create(item.PublicId, item.JobType,
                    item.EntityType, item.EntityId, item.PayloadJson, completion).Write(item.ResultJson) };
        }
        if (action == "retry" && retryResult is not null) row = row with { ResultJson = retryResult };
        if (action == "retry" && ReadCompletion(item) is null && item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue)
        {
            row = row with { RelatedTaskRemediationType = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                .Where(task => task.Id == item.EntityId.Value && !task.IsDeleted).Select(task => task.RemediationType).SingleOrDefaultAsync(ct) };
            var changedDestinations = await AccessSynchronizationDependencyQuery.ChangedQueryDestinationsAsync(_db, [item.EntityId.Value], ct);
            if (changedDestinations.GetValueOrDefault(item.EntityId.Value) is { } changedDestination)
                throw new InvalidOperationException(changedDestination);
            var dependencies = await AccessSynchronizationDependencyQuery.ForTasksAsync(_db, [item.EntityId.Value], ct);
            var block = AccessSynchronizationDependencyQuery.RetryBlockReason(AccessSynchronizationDependencyQuery.ForExecution(
                dependencies.GetValueOrDefault(item.EntityId.Value) ?? [], item.ParentExecutionQueueItemId));
            if (block is not null) throw new InvalidOperationException(block);
        }
        var state = ExecutionQueueActionPolicy.Evaluate(row, true, executionBlock);
        var capability = action switch
        {
            "pause" => state.CanPause, "resume" => state.CanResume, "retry" => state.CanRetry, "cancel" => state.CanCancel,
            _ => throw new InvalidOperationException("La acción solicitada no es válida para la cola del Worker.")
        };
        if (!capability.Allowed) throw new InvalidOperationException(capability.BlockReason);
    }

    private async Task<string?> ResolveQueueExecutionBlockReasonAsync(ExecutionQueueItem item, bool allowFutureScheduling, CancellationToken ct)
    {
        var flows = await _db.ApprovalWorkflows.AsNoTracking()
            .Where(x => x.SourceType == "Model" && x.SourceId == item.PublicId && x.IsCurrent).ToListAsync(ct);
        if (GovernedExecutionQueueJobTypes.Contains(item.JobType) || flows.Count > 0)
        {
            try { if (!ModelChangeApprovalGate.IsSatisfied(item, flows)) return MissingModelApprovals; }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException)
            { return "No se pudo validar la propuesta de cambio; actualice su definición antes de ejecutar."; }
        }
        var block = AccessChangeTaskApplicationService.ResolveExpirationExecutionTimeBlockReason(item, DateTimeOffset.UtcNow, allowFutureScheduling);
        return string.IsNullOrWhiteSpace(block) ? null : block;
    }

    private async Task<string?> ResolveQueueResumeBlockReasonAsync(ExecutionQueueItem item, CancellationToken ct)
    {
        var executionBlock = await ResolveQueueExecutionBlockReasonAsync(item, true, ct);
        if (executionBlock is not null) return executionBlock;
        if (item.JobType is (ExecutionQueueTypes.AccessRemediationExecution
            or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission))
        {
            var taskId = ResolveAccessRemediationTaskId(item);
            var task = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            var other = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.EntityId == taskId && x.Id != item.Id
                    && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution || x.JobType == ExecutionQueueTypes.GrantPermission
                        || x.JobType == ExecutionQueueTypes.RevokePermission || x.JobType == ExecutionQueueTypes.AccessRemediationObservation))
                .AnyAsync(x => (x.JobType != ExecutionQueueTypes.AccessRemediationObservation && x.Id > item.Id)
                    || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Paused, ct);
            return AccessResumeBlockReason(task, other, ReadCompletion(item) is not null);
        }
        return null;
    }

    private static string? AccessResumeBlockReason(AccessRemediationTask? task, bool otherExecution, bool completionOnly = false)
        => completionOnly ? otherExecution ? AccessRemediationExecutionPolicy.HistoricalExecutionRetryBlockReason : null
            : task is null || task.Status is not (AccessRemediationStatuses.Approved or AccessRemediationStatuses.PendingExecution
            or AccessRemediationStatuses.Running or AccessRemediationStatuses.Failed)
            ? "La tarea gobernada no admite continuar esta ejecución; revise su estado actual."
            : task.ApprovalCount < task.RequiredApprovalCount ? "La operación todavía requiere aprobaciones."
            : otherExecution ? AccessRemediationExecutionPolicy.HistoricalExecutionRetryBlockReason
            : AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(task.Status, task.ResultSummary, task.IsDryRunOnly, task.RemediationType);
}
