using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed class PolicyAccessReconciliationExecutionScopeService(SataxisDbContext db)
{
    public async Task<PolicyAccessReconciliationScope?> ReadTaskScopeAsync(AccessRemediationTask task,
        long personId, CancellationToken cancellationToken)
    {
        var originIds = await db.Set<AccessRemediationTaskOrigin>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.AccessRemediationTaskId == task.Id)
            .Select(x => x.ExecutionQueueItemId).Distinct().ToListAsync(cancellationToken);
        if (originIds.Count == 0) return null;
        var scopes = new List<PolicyAccessReconciliationScope>();
        foreach (var originId in originIds)
        {
            var scope = await ReadOriginScopeAsync(originId, personId, cancellationToken)
                ?? throw new InvalidOperationException("La sincronización derivada no conserva el alcance de su origen; no puede reconciliar toda la Aplicación.");
            if (!scope.AllowsAccount(task.AccountId ?? 0))
            {
                var grants = scope.PreparedAccounts.Where(item => item.AccountId == task.AccountId
                    && item.RecipientId == task.ApplicationConnectorAccountRecipientId).ToArray();
                if (grants.Length == 0) continue;
                var roles = grants.SelectMany(item => item.RoleIds).Distinct().ToArray();
                var permissions = grants.SelectMany(item => item.PermissionIds).Distinct().ToArray();
                scope = new([], roles, permissions, GrantTechnicalRoleIds: roles, GrantTechnicalPermissionIds: permissions);
            }
            if (scope.RequestedTechnicalRoleIds.Count != 0 || (scope.RemovedRequestedTechnicalRoleIds?.Count ?? 0) != 0)
                throw new InvalidOperationException("La sincronización derivada no conserva destinos físicos estables.");
            scopes.Add(scope);
        }
        var roleIds = scopes.SelectMany(x => x.TechnicalRoleIds).Distinct().ToArray();
        var permissionIds = scopes.SelectMany(x => x.TechnicalPermissionIds).Distinct().ToArray();
        return new([], roleIds, permissionIds, AccountIds: [task.AccountId ?? 0],
            RemovedTechnicalRoleIds: scopes.SelectMany(x => x.ReconcileRemovedTargets ? x.TechnicalRoleIds : x.RemovedTechnicalRoleIds ?? []).Distinct().ToArray(),
            RemovedTechnicalPermissionIds: scopes.SelectMany(x => x.ReconcileRemovedTargets ? x.TechnicalPermissionIds : x.RemovedTechnicalPermissionIds ?? []).Distinct().ToArray(),
            GrantTechnicalRoleIds: scopes.SelectMany(x => x.GrantTechnicalRoleIds ?? x.TechnicalRoleIds).Distinct().ToArray(),
            GrantTechnicalPermissionIds: scopes.SelectMany(x => x.GrantTechnicalPermissionIds ?? x.TechnicalPermissionIds).Distinct().ToArray(),
            SynchronizationTargets: scopes.Any(x => x.SynchronizationTargets is not null)
                ? scopes.SelectMany(x => x.SynchronizationTargets ?? []).Distinct().ToArray() : null);
    }

    internal async Task<PolicyAccessReconciliationScope?> ReadOriginScopeAsync(long originId, long personId,
        CancellationToken cancellationToken, long? permissionIdForPreflight = null)
    {
        var visited = new HashSet<long>();
        var requiresScope = false;
        long? currentId = originId;
        while (currentId.HasValue)
        {
            if (!visited.Add(currentId.Value)) throw new InvalidOperationException("El origen contiene un ciclo y no permite comprobar el alcance.");
            var queue = await ExecutionQueueDependencyQuery.ReadCommitted(db)
                .FirstOrDefaultAsync(x => x.Id == currentId.Value && !x.IsDeleted, cancellationToken)
                ?? throw new InvalidOperationException("No se encontró el origen necesario para comprobar el alcance.");
            var checkpoint = await ModelReconciliationCheckpointReader.ReadAsync(db, queue, cancellationToken);
            if (queue.JobType == ExecutionQueueTypes.PositionModelApplication)
            {
                using var payload = System.Text.Json.JsonDocument.Parse(queue.PayloadJson);
                if (payload.RootElement.TryGetProperty("operationVariant", out var variant)
                    && variant.GetString() == FormalOrganizationModelProposalVariants.PositionReconciliation
                    && (!payload.RootElement.GetProperty("execute").GetBoolean() || payload.RootElement.GetProperty("dryRun").GetBoolean()))
                    return PolicyAccessReconciliationScope.Empty;
            }
            if (queue.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
                return PolicyAccessReconciliationScope.Empty;
            requiresScope |= queue.JobType is ExecutionQueueTypes.AccessModelReconciliation
                or ExecutionQueueTypes.AccessModelPersonReconciliation or ExecutionQueueTypes.PositionModelApplication
                or ExecutionQueueTypes.LaborRoleModelApplication or ExecutionQueueTypes.RoleModelApplication
                or ExecutionQueueTypes.PermissionModelApplication or ExecutionQueueTypes.LaborRoleAssignment
                or ExecutionQueueTypes.LaborRoleRemoval or ExecutionQueueTypes.PersonAgileRoleAssignmentApplication
                or ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval
                || queue.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
                    && queue.EntityType is nameof(PositionLaborRole) or nameof(OrganizationUnitPositionLaborRole);
            if (checkpoint is not null)
            {
                if (!checkpoint.PopulationResolved && queue.EntityType is nameof(LaborRole) or nameof(Position) or nameof(OrganizationUnitPosition) or nameof(OrganizationUnit))
                    throw new InvalidOperationException("El cambio formal todavía no confirmó su aplicación y población.");
                if (!checkpoint.PopulationResolved && queue.EntityType is nameof(PositionLaborRole) or nameof(OrganizationUnitPositionLaborRole))
                    throw new InvalidOperationException("La baja formal todavía no confirmó su aplicación y población.");
                if (checkpoint.EntityType != queue.EntityType || checkpoint.EntityId != queue.EntityId
                    || !checkpoint.PersonScopes.TryGetValue(personId, out var scope))
                    throw new InvalidOperationException("El origen no conserva un alcance válido para la Identidad de la tarea.");
                if (queue.RequestSource == FormalLogicalAccountCause.ContinuationSource)
                    return await FormalLogicalAccountCause.RevalidateContinuationAsync(db, queue, personId, scope, cancellationToken);
                if (queue.RequestSource == LogicalAccountPackageContinuation.Source)
                    return await LogicalAccountPackageContinuation.ReadScopeAsync(db, queue, personId, cancellationToken);
                scope = await ScheduledLogicalAccountPreparation.ReadPreparedScopeAsync(db, queue, personId, scope, cancellationToken);
                var unappliedReturn = await UnappliedFormalReturnCompensation.ReadAsync(db, personId, queue, scope, cancellationToken);
                if (unappliedReturn is not null) scope = unappliedReturn.WithoutCompensation(scope);
                if (permissionIdForPreflight is long permissionId && scope.TechnicalPermissionIds.Contains(permissionId)
                    && await FormalDirectPermissionPartition.WasUsedAsync(db, queue, cancellationToken))
                {
                    var units = await FormalDirectPermissionPartition.ReadAsync(db, queue, scope, cancellationToken);
                    return units?.Values.SingleOrDefault(unit => unit.TechnicalPermissionIds.Contains(permissionId))
                        ?? throw new InvalidOperationException("El Permiso perdió la independencia comprobada al planificar su reconciliación.");
                }
                return scope;
            }
            currentId = queue.ParentExecutionQueueItemId;
        }
        if (requiresScope)
            throw new InvalidOperationException("El cambio que originó la tarea no conserva su alcance; debe resolverse antes de ejecutar o ampliar la reconciliación.");
        return null;
    }

    internal async Task<IReadOnlyList<PolicyAccessReconciliationScope>> ReadAuthorizedTaskScopesAsync(
        AccessRemediationTask task, long personId, string operation, CancellationToken cancellationToken)
    {
        var originIds = await db.Set<AccessRemediationTaskOrigin>().AsNoTracking().IgnoreQueryFilters()
            .Where(origin => !origin.IsDeleted && origin.AccessRemediationTaskId == task.Id)
            .Select(origin => origin.ExecutionQueueItemId).Distinct().ToArrayAsync(cancellationToken);
        var scopes = new List<PolicyAccessReconciliationScope>();
        foreach (var originId in originIds)
        {
            var scope = await ReadOriginScopeAsync(originId, personId, cancellationToken, task.TechnicalPermissionId);
            if (scope?.AllowsPhysicalOperation(task.AccountId ?? 0, task.TechnicalRoleId, task.TechnicalPermissionId, operation,
                    task.ApplicationConnectorAccountRecipientId) == true
                && MatchesSynchronizationTarget(scope, task))
                scopes.Add(scope);
        }
        return scopes;
    }

    public async Task<string?> ValidateAsync(AccessRemediationTask task, long personId,
        string operation, CancellationToken cancellationToken, long? candidateOriginId = null)
    {
        if (task.RemediationType == AccessRemediationTypes.RecipientClosureVerification)
        {
            if (operation != TechnicalPermissionOperationTypes.Query)
                return "La verificación de cierre sólo autoriza consultas físicas.";
            try
            {
                var scope = await ReadRecipientClosureScopeAsync(task, personId, cancellationToken, candidateOriginId);
                return task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue
                    ? scope.AllowsPhysicalOperation(task.AccountId!.Value, task.TechnicalRoleId,
                        task.TechnicalPermissionId, operation) ? null : "El destino quedó fuera del alcance de la consulta de cierre."
                    : null;
            }
            catch (InvalidOperationException error) { return error.Message; }
        }
        if (!task.TechnicalRoleId.HasValue && !task.TechnicalPermissionId.HasValue) return null;
        var originIds = candidateOriginId.HasValue ? new List<long> { candidateOriginId.Value }
            : await db.Set<AccessRemediationTaskOrigin>().AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccessRemediationTaskId == task.Id)
                .Select(x => x.ExecutionQueueItemId).Distinct().ToListAsync(cancellationToken);
        var hasScopedOrigin = false;
        var allowed = false;
        foreach (var originId in originIds)
        {
            var scope = await ReadOriginScopeAsync(originId, personId, cancellationToken);
            if (scope is null) continue;
            hasScopedOrigin = true;
            allowed |= scope.AllowsPhysicalOperation(task.AccountId ?? 0,
                task.TechnicalRoleId, task.TechnicalPermissionId, operation, task.ApplicationConnectorAccountRecipientId)
                && MatchesSynchronizationTarget(scope, task);
        }
        return hasScopedOrigin && !allowed
            ? "La tarea quedó fuera de las Identidades, Cuentas, destinos o acciones del cambio que la originó."
            : null;
    }

    internal async Task<PolicyAccessReconciliationScope> ReadRecipientClosureScopeAsync(AccessRemediationTask task,
        long personId, CancellationToken ct, long? candidateOriginId = null)
    {
        var originIds = candidateOriginId.HasValue ? new List<long> { candidateOriginId.Value }
            : await db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
                .Where(link => !link.IsDeleted && link.AccessRemediationTaskId == task.Id)
                .Select(link => link.ExecutionQueueItemId).ToListAsync(ct);
        var origin = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(queue => !queue.IsDeleted && originIds.Contains(queue.Id)
                && queue.EntityType == nameof(AccessRemediationTask) && queue.EntityId == task.Id
                && queue.JobType == ExecutionQueueTypes.AccessRemediationExecution
                && queue.OperationType == ExecutionOperationTypes.Query
                && queue.RequestSource == "SATAxis.VerificacionCierreReceptor")
            .OrderByDescending(queue => queue.Id).FirstOrDefaultAsync(ct);
        var checkpoint = origin is null ? null : PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson);
        if (task.PersonId != personId || task.AccountId is not > 0
            || task.TechnicalRoleId.HasValue && task.TechnicalPermissionId.HasValue
            || origin?.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected
            || checkpoint is null || checkpoint.EntityType != nameof(AccessRemediationTask) || checkpoint.EntityId != task.Id
            || checkpoint.PersonScopes.Count != 1 || !checkpoint.PersonScopes.TryGetValue(personId, out var scope)
            || scope.AccountIds is not { Count: 1 } || !scope.AccountIds.Contains(task.AccountId.Value)
            || !scope.HasTechnicalTargets || scope.RequestedTechnicalRoleIds.Count != 0
            || (scope.RemovedRequestedTechnicalRoleIds?.Count ?? 0) != 0
            || scope.GrantTechnicalRoleIds is not { Count: 0 } || scope.GrantTechnicalPermissionIds is not { Count: 0 }
            || scope.ReconcileRemovedTargets || (scope.RemovedTechnicalRoleIds?.Count ?? 0) != 0
            || (scope.RemovedTechnicalPermissionIds?.Count ?? 0) != 0
            || scope.SynchronizationTargets is not { Count: 1 } || !MatchesSynchronizationTarget(scope, task))
            throw new InvalidOperationException("La consulta de cierre no conserva el alcance exacto de su Persona, Cuenta y vínculo receptor.");
        var target = scope.SynchronizationTargets.Single();
        if (origin!.ParentExecutionQueueItemId is long parentId)
        {
            var parent = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [parentId]).AsNoTracking().SingleOrDefaultAsync(ct);
            if (parent?.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview
                && (task.ApplicationConnectorAccountRecipientId is not long recipientId || task.ConnectorId is not long connectorId
                    || await AccountRecipientRetentionReviewService.AuthorizedOriginAsync(db, parentId, recipientId, connectorId, ct) is null))
                throw new InvalidOperationException("La revisión de vínculos no conserva la autorización de esta consulta exacta.");
        }
        if (!await db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters().AnyAsync(link =>
                !link.IsDeleted && link.Id == task.ApplicationConnectorAccountRecipientId && link.PersonId == personId
                && link.AccountTechnicalConnectionId == task.AccountTechnicalConnectionId
                && !link.AccountTechnicalConnection.IsDeleted && link.AccountTechnicalConnection.AccountId == task.AccountId
                && link.AccountTechnicalConnection.ConnectorId == task.ConnectorId
                && link.AccountTechnicalConnection.TechnicalConnectionId == target.TechnicalConnectionId
                && !link.BusinessApplicationConnector.IsDeleted
                && link.BusinessApplicationConnector.BusinessApplicationId == task.BusinessApplicationId
                && link.BusinessApplicationConnector.ConnectorId == task.ConnectorId, ct))
            throw new InvalidOperationException("El vínculo receptor dejó de coincidir con la identidad autorizada para la consulta de cierre.");
        return scope;
    }

    private static bool MatchesSynchronizationTarget(PolicyAccessReconciliationScope scope, AccessRemediationTask task)
        => scope.SynchronizationTargets is null || scope.SynchronizationTargets.Any(x =>
            x.AccountId == task.AccountId && x.AccountTechnicalConnectionId == task.AccountTechnicalConnectionId
            && x.ConnectorId == task.ConnectorId && x.BusinessApplicationId == task.BusinessApplicationId
            && x.ApplicationConnectorAccountRecipientId == task.ApplicationConnectorAccountRecipientId);
}
