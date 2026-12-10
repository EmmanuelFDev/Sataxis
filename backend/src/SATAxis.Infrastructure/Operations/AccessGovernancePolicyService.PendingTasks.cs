using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessGovernancePolicyService
{
    Task IAccessPolicyPendingTaskCoordinator.RequireNoReservedTasksAsync(Guid policyId, CancellationToken ct)
        => RequireNoReservedTasksAsync(policyId, ct);

    Task<IReadOnlyList<Guid>> IAccessPolicyPendingTaskCoordinator.RefreshAsync(Guid policyId, bool forceReauthorization, CancellationToken ct)
        => RefreshPendingTasksAsync(policyId, ct, forceReauthorization);

    Task IAccessPolicyPendingTaskCoordinator.DispatchAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
        => DispatchRefreshedTasksAsync(ids, ct);

    private async Task RequireNoReservedTasksAsync(Guid policyId, CancellationToken ct)
    {
        var id = policyId.ToString();
        var tasks = await _db.AccessRemediationTasks.AsNoTracking()
            .Where(task => !task.IsDeleted && task.ExecutedAt == null
                && (task.Status == AccessRemediationStatuses.Created
                    || task.Status == AccessRemediationStatuses.PendingApproval
                    || task.Status == AccessRemediationStatuses.Approved
                    || task.Status == AccessRemediationStatuses.PendingExecution)
                && (task.TechnicalRoleId != null && task.TechnicalPermissionId == null
                    || task.TechnicalRoleId == null && task.TechnicalPermissionId != null)
                && task.GovernancePolicyIds.Contains(id))
            .Select(task => new { task.Id, task.TaskNumber, task.GovernancePolicyIds }).ToArrayAsync(ct);
        foreach (var task in tasks)
            if (task.GovernancePolicyIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Contains(id, StringComparer.OrdinalIgnoreCase)
                && await HasReservedExecutionAsync(task.Id, ct))
                throw ReservedTaskException(task.TaskNumber);
    }

    private async Task<bool> HasReservedExecutionAsync(long taskId, CancellationToken ct)
    {
        // La reserva compartida con el escritor de tareas impide que el Worker reclame
        // una fila Queued entre esta comprobación y el commit del cambio de política.
        var jobs = await AccessRemediationTaskDefinitionWriter.LockExecutionsAsync(_db, taskId, ct);
        if (jobs.Any(item => !item.IsDeleted && item.Status == ExecutionQueueStatuses.Running)) return true;
        return jobs.Any(item => !item.IsDeleted
            && (item.Status is ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled
                    or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused
                || (item.JobType is ExecutionQueueTypes.AccessRemediationExecution
                    or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
                    && (item.StartedAt != null || item.Attempts > 0))
            && (item.JobType is ExecutionQueueTypes.AccessRemediationExecution
                or ExecutionQueueTypes.AccessRemediationObservation
                or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission));
    }

    private static GovernancePolicyChangeBlockedException ReservedTaskException(string taskNumber) => new(
        $"No se puede cambiar la política: la tarea {taskNumber} tiene una ejecución reservada o histórica. "
        + "Resuelva esa ejecución antes de cambiar el gobierno de acceso.");

    // El cambio de una PA no altera el acceso esperado. Renueva la autorización
    // de solicitudes todavía no ejecutadas que dependían de esa política.
    private async Task<IReadOnlyList<Guid>> RefreshPendingTasksAsync(Guid changedPolicyId, CancellationToken ct,
        bool forceReauthorization = false)
    {
        var policyId = changedPolicyId.ToString();
        var taskIds = await _db.AccessRemediationTasks.AsNoTracking()
            .Where(task => !task.IsDeleted && task.ExecutedAt == null
                && (task.Status == AccessRemediationStatuses.Created
                    || task.Status == AccessRemediationStatuses.PendingApproval
                    || task.Status == AccessRemediationStatuses.Approved
                    || task.Status == AccessRemediationStatuses.PendingExecution)
                && (task.TechnicalRoleId != null && task.TechnicalPermissionId == null
                    || task.TechnicalRoleId == null && task.TechnicalPermissionId != null)
                && task.GovernancePolicyIds.Contains(policyId))
            .Select(task => task.Id).ToArrayAsync(ct);
        var readyForDispatch = new List<Guid>();
        if (taskIds.Length == 0) return readyForDispatch;
        var audit = _audit ?? throw new InvalidOperationException("La actualización de aprobaciones requiere auditoría transaccional.");
        foreach (var taskId in taskIds)
        {
            var task = await _db.AccessRemediationTasks.SingleAsync(value => value.Id == taskId, ct);
            if (!task.GovernancePolicyIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Contains(policyId, StringComparer.OrdinalIgnoreCase)) continue;
            if (task.TechnicalRoleId.HasValue == task.TechnicalPermissionId.HasValue) continue;
            // La cola puede haber sido reclamada por el Worker. Cambiar la PA ahora dejaría
            // la tarea con una ejecución vieja que no admite recalcular su gobierno.
            if (await HasReservedExecutionAsync(task.Id, ct)) throw ReservedTaskException(task.TaskNumber);

            var operation = AccessRemediationTaskService.NormalizeRemediationOperation(
                task.RemediationType, task.RecommendedAction);
            var effective = task.TechnicalRoleId is long roleId
                ? await ResolveForTechnicalRoleAsync(roleId, operation, ct)
                : await ResolveForTechnicalPermissionAsync(task.TechnicalPermissionId!.Value, operation, ct);
            var workflow = await _db.ApprovalWorkflows.SingleOrDefaultAsync(flow => flow.SourceType == "Access"
                && flow.SourceId == task.PublicId && flow.IsCurrent, ct);
            var reasonContext = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
            var frozenLevels = workflow?.Levels ?? reasonContext?.DeferredApprovalLevels;
            var currentLevels = effective.ApprovalLevels ?? [];
            if (!forceReauthorization && task.GovernancePolicyIds == string.Join(",", effective.PolicyIds)
                && (frozenLevels?.Count ?? task.RequiredApprovalCount) == effective.RequiredApprovalCount
                && (frozenLevels is null || ApprovalPolicyFlowValidation.SameLevels(frozenLevels, currentLevels))
                && task.RequiresEvidence == effective.RequiresEvidence
                && task.RequiresJustification == effective.RequiresJustification) continue;

            if (workflow?.Status == "Approved") continue;
            if (task.RequiredApprovalCount > 0 && frozenLevels is not null && effective.RequiredApprovalCount > 0)
            {
                if (!ApprovalContinuityPersistence.SameStructure(frozenLevels, currentLevels)
                    || !effective.PolicyIds.Contains(changedPolicyId))
                    throw new GovernancePolicyChangeBlockedException(
                        $"La tarea {task.TaskNumber} tiene aprobaciones pendientes con esta política.");
                if (task.RequiresEvidence != effective.RequiresEvidence)
                {
                    task.RequiresEvidence = effective.RequiresEvidence;
                    await _db.SaveChangesAsync(ct);
                }
                continue;
            }

            if (effective.RequiredApprovalCount > 0)
            {
                var requester = await AccessRemediationRequesterResolver.ForTaskAsync(_db, task, ct);
                try
                {
                    await ApprovalWorkflowCapacity.RequireCompletableAsync(_db, "Access", effective.ApprovalLevels ?? [],
                        requester, task.AllowRequesterSelfApproval, new HashSet<long>(), ct);
                }
                catch (InvalidOperationException error)
                {
                    throw new GovernancePolicyChangeBlockedException(
                        $"No se puede cambiar la política: la tarea {task.TaskNumber} quedaría sin aprobadores elegibles. {error.Message}", error);
                }
            }

            var before = new { task.GovernancePolicyIds, task.RequiredApprovalCount, task.ApprovalCount, task.Status };
            await ApprovalWorkflowPersistence.SupersedeAsync(_db, "Access", task.PublicId, ct);
            var now = DateTimeOffset.UtcNow;
            foreach (var approval in await _db.AccessRemediationApprovals
                .Where(value => value.AccessRemediationTaskId == task.Id).ToArrayAsync(ct))
            {
                approval.IsDeleted = true;
                approval.DeletedAt = now;
            }
            task.ApprovalCount = 0;
            task.GovernancePolicyIds = string.Join(",", effective.PolicyIds);
            task.EffectiveGovernancePolicyName = effective.EffectivePolicyName;
            task.RequiredApprovalCount = effective.RequiredApprovalCount;
            task.RequiresJustification = effective.RequiresJustification;
            task.RequiresEvidence = effective.RequiresEvidence;
            task.ApprovalLevelsForNewWorkflow = currentLevels.ToList();
            if (OperationReasonContextStorage.Read(task.OperationReasonContextJson) is { } context)
                task.OperationReasonContextJson = OperationReasonContextStorage.Write(context with
                {
                    Required = effective.RequiresJustification,
                    DeferredApprovalLevels = effective.RequiredApprovalCount > 0 ? effective.ApprovalLevels?.ToArray() : null,
                    DeferredApprovalResolution = null
                });
            task.Status = effective.RequiredApprovalCount > 0 ? AccessRemediationStatuses.PendingApproval
                : task.IsAutomatic ? AccessRemediationStatuses.PendingExecution : AccessRemediationStatuses.Created;
            task.ErrorMessage = string.Empty;
            task.UpdatedAt = now;
            var decision = WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson);
            task.WorkerDispatchMetadataJson = decision is null ? "{}" : WorkerDispatchMetadata.Serialize(
                WorkerDispatchMetadata.Create(WorkerDispatchGroups.TechnicalAccessChange, decision.Mode,
                    effective.RequiredApprovalCount > 0 || decision.Mode != WorkerDispatchModes.Manual
                        ? WorkerDispatchStatuses.PendingApproval : WorkerDispatchStatuses.WaitingManual,
                    string.Empty, effective.EffectivePolicyName, 0, effective.RequiredApprovalCount));
            await _db.SaveChangesAsync(ct);
            await audit.WriteAsync("RemediationGovernanceRefreshed", nameof(AccessRemediationTask), task.PublicId,
                oldValues: before,
                newValues: new { task.GovernancePolicyIds, task.RequiredApprovalCount, task.ApprovalCount, task.Status },
                cancellationToken: ct, module: "Gobierno de acceso", category: "Tareas pendientes",
                message: "Se actualizó la aprobación pendiente por un cambio de política de acceso.");
            if (task.Status == AccessRemediationStatuses.PendingExecution && task.IsAutomatic)
                readyForDispatch.Add(task.PublicId);
        }
        return readyForDispatch;
    }

    private async Task DispatchRefreshedTasksAsync(IReadOnlyCollection<Guid> taskIds, CancellationToken ct)
    {
        if (_audit is null || _executionQueue is null || taskIds.Count == 0) return;
        var dispatcher = new AutomaticAccessRemediationDispatcher(_db, _audit, _executionQueue);
        foreach (var taskId in taskIds)
        {
            var task = await _db.AccessRemediationTasks.SingleOrDefaultAsync(value => value.PublicId == taskId, ct);
            if (task is not null)
                await dispatcher.TryQueueAsync(task, "AccessGovernancePolicyChanged", ct, shouldResolveUndecided: true);
        }
    }
}
