using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    internal const string ExplicitSynchronizationSource = "SATAxis.SincronizacionExplicita";
    internal const string DirectScopedReconciliationSource = "SATAxis.ReconciliacionAcotada";

    private async Task<int> QueueExplicitSynchronizationAsync(Person person,
        IReadOnlyCollection<ApplicationConnectorAccountRecipient> recipients, string reason,
        PolicyAccessReconciliationScope? requestedScope, long? originId,
        PolicyAccessReconciliationProgress progress, CancellationToken ct)
        => await QueueSynchronizationTargetsAsync(person, recipients.Select(x => new AccountAccessSynchronizationTarget(
            x.AccountTechnicalConnection.AccountId, x.AccountTechnicalConnectionId,
            x.AccountTechnicalConnection.TechnicalConnectionId, x.BusinessApplicationConnector.ConnectorId,
            x.BusinessApplicationConnector.BusinessApplicationId, x.Id)).ToArray(),
            reason, requestedScope, originId, progress, ct);

    private async Task<int> QueueSynchronizationTargetsAsync(Person person,
        IReadOnlyCollection<AccountAccessSynchronizationTarget> targets, string reason,
        PolicyAccessReconciliationScope? requestedScope, long? originId,
        PolicyAccessReconciliationProgress progress, CancellationToken ct,
        bool includeInactiveCatalogTargets = false,
        string applicationScope = AccountAccessSynchronizationSelection.LinkedApplications,
        long? authorizationOriginId = null, bool recoverAccounts = true)
    {
        if (targets.Count == 0) return 0;
        var connectorIds = targets.Select(x => x.ConnectorId).Distinct().ToArray();
        var connectors = await _db.Connectors.IgnoreQueryFilters().Include(x => x.TechnicalConnection)
            .Where(x => !x.IsDeleted && connectorIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        foreach (var connectorId in connectorIds)
            if (!connectors.TryGetValue(connectorId, out var connector)
                || !ActiveEntityStatuses.Contains(connector.Status) || !ConnectorAccountIdentification.CanResolve(connector))
                progress.Issues.Add("Un Conector del alcance no permite verificar automáticamente la identidad externa.");
        if (progress.Issues.Count > 0) return 0;

        // Un segundo clic no duplica una solicitud que todavía está consultando. Una solicitud
        // terminada, incluso fallida, nunca vuelve a ejecutarse por esta vía.
        var identityIds = targets.Select(x => x.AccountTechnicalConnectionId).Distinct().ToArray();
        var targetIdentities = targets.Select(x => (x.AccountTechnicalConnectionId, x.BusinessApplicationId)).ToHashSet();
        var activeSynchronizations = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == person.Id
                && x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"
                && x.AccountTechnicalConnectionId.HasValue && x.BusinessApplicationId.HasValue
                && identityIds.Contains(x.AccountTechnicalConnectionId.Value)
                && ActiveTaskStatuses.Contains(x.Status))
            .Select(x => new { IdentityId = x.AccountTechnicalConnectionId!.Value,
                ApplicationId = x.BusinessApplicationId!.Value }).ToArrayAsync(ct);
        if (activeSynchronizations.Any(x => targetIdentities.Contains((x.IdentityId, x.ApplicationId))))
        {
            progress.Issues.Add("Ya hay una sincronización física activa dentro del alcance. Espere su resultado antes de iniciar otra.");
            return 0;
        }

        var targetKeys = targets.Select(x => (x.BusinessApplicationId, x.ConnectorId)).ToHashSet();
        var applicationIds = targetKeys.Select(x => x.BusinessApplicationId).Distinct().ToArray();
        var accountIds = targets.Select(x => x.AccountId).Distinct().ToArray();
        var roleRows = (await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.BusinessApplicationId.HasValue && x.ConnectorId.HasValue
                && applicationIds.Contains(x.BusinessApplicationId.Value) && connectorIds.Contains(x.ConnectorId.Value)
                && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                && x.TechnicalAccessResourceId.HasValue && (includeInactiveCatalogTargets || ActiveEntityStatuses.Contains(x.Status)
                    || _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().Any(assignment => !assignment.IsDeleted
                        && accountIds.Contains(assignment.AccountId) && assignment.TechnicalRoleId == x.Id
                        && assignment.ObservedState == TechnicalAccessAssignmentStates.Present)))
            .Select(x => new { x.Id, x.Status, ApplicationId = x.BusinessApplicationId!.Value, ConnectorId = x.ConnectorId!.Value })
            .ToArrayAsync(ct)).Where(x => targetKeys.Contains((x.ApplicationId, x.ConnectorId))).ToArray();
        var permissionRows = (await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && applicationIds.Contains(x.BusinessApplicationId)
                && connectorIds.Contains(x.ConnectorId) && (includeInactiveCatalogTargets || ActiveEntityStatuses.Contains(x.Status)
                    || _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().Any(assignment => !assignment.IsDeleted
                        && accountIds.Contains(assignment.AccountId) && assignment.TechnicalPermissionId == x.Id
                        && assignment.ObservedState == TechnicalAccessAssignmentStates.Present)))
            .Select(x => new { x.Id, x.Status, x.BusinessApplicationId, x.ConnectorId }).ToArrayAsync(ct))
            .Where(x => targetKeys.Contains((x.BusinessApplicationId, x.ConnectorId))).ToArray();
        var roles = roleRows.Select(x => x.Id).ToArray();
        var permissions = permissionRows.Select(x => x.Id).ToArray();
        var scope = requestedScope ?? new PolicyAccessReconciliationScope([], roles, permissions,
            ReconcileRemovedTargets: true, AccountIds: accountIds,
            GrantTechnicalRoleIds: roleRows.Where(x => ActiveEntityStatuses.Contains(x.Status)).Select(x => x.Id).ToArray(),
            GrantTechnicalPermissionIds: permissionRows.Where(x => ActiveEntityStatuses.Contains(x.Status)).Select(x => x.Id).ToArray());
        scope = await new PolicyAccessReconciliationScopeMaterializer(_db).MaterializeAsync(scope, ct);
        if (!recoverAccounts && requestedScope is not null
            && (scope.TechnicalRoleIds.Except(requestedScope.TechnicalRoleIds).Any()
                || scope.TechnicalPermissionIds.Except(requestedScope.TechnicalPermissionIds).Any()
                || (scope.GrantTechnicalRoleIds ?? scope.TechnicalRoleIds)
                    .Except(requestedScope.GrantTechnicalRoleIds ?? requestedScope.TechnicalRoleIds).Any()
                || (scope.GrantTechnicalPermissionIds ?? scope.TechnicalPermissionIds)
                    .Except(requestedScope.GrantTechnicalPermissionIds ?? requestedScope.TechnicalPermissionIds).Any()))
        {
            progress.Issues.Add("Cambió el alcance técnico de la sincronización. Solicite una nueva sincronización.");
            return 0;
        }
        scope = scope with { AccountIds = accountIds, SynchronizationTargets = targets.ToArray() };
        OperationReasonContext? reasonContext = null;
        if (!originId.HasValue && authorizationOriginId.HasValue)
        {
            var authorized = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(item => item.Id == authorizationOriginId.Value && !item.IsDeleted)
                .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(ct);
            reasonContext = OperationReasonContextStorage.ReadReused(authorized.PayloadJson, authorized.PublicId);
        }
        if (!originId.HasValue && reasonContext is null)
        {
            var user = _requester?.SysUserPublicId;
            var hasReason = !string.IsNullOrWhiteSpace(reason);
            reasonContext = new OperationReasonContext(hasReason ? user.HasValue ? "HumanCaptured" : "Unknown" : "Absent",
                user.HasValue ? "Human" : "Unknown", user,
                hasReason ? user.HasValue ? "Human" : "Unknown" : "None", hasReason ? user : null,
                null, false);
        }
        var origin = originId.HasValue
            ? await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == originId, ct)
            : new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
                OperationType = ExecutionOperationTypes.Reconcile, EntityType = nameof(Person), EntityId = person.Id,
                Status = ExecutionQueueStatuses.Running, StartedAt = DateTimeOffset.UtcNow,
                ParentExecutionQueueItemId = authorizationOriginId,
                RequestedBySysUserId = authorizationOriginId.HasValue ? null : _requester?.SysUserId ?? _db.CurrentActorId,
                PayloadJson = JsonSerializer.Serialize(new { personIds = new[] { person.Id }, reason,
                    reasonContext, applicationScope, accountIds, execute = true, dryRun = false })
            };
        if (originId.HasValue && (origin.EntityType != nameof(Person) || origin.EntityId != person.Id
                || origin.RequestSource != DirectScopedReconciliationSource))
            throw new InvalidOperationException("La recuperación física requiere una solicitud explícita de sincronización.");
        origin.RequestSource = ExplicitSynchronizationSource;
        origin.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = scope }).Write("{}");
        if (!originId.HasValue)
            await ExecutionQueueModelRegistration.RegisterNewAsync(_db, origin, [person.Id],
                declaredResources: null, baseSnapshotJson: "{}", ct);
        else await _db.SaveChangesAsync(ct);
        progress.OriginExecutionQueueItemId = origin.Id;
        if (recoverAccounts)
        {
            var recoveryOrigins = await GetSynchronizationRecoveryOriginsByInternalIdAsync(person.Id, targets.ToArray(), ct);
            await RecoverSynchronizationOperabilityByInternalIdAsync(person.Id, targets.ToArray(), origin.Id, recoveryOrigins, ct);
        }
        if (recoverAccounts && await TryScheduleSynchronizationAccountRecoveryAsync(origin, targets, ct))
        {
            origin.Status = ExecutionQueueStatuses.Completed;
            origin.FinishedAt = DateTimeOffset.UtcNow;
            origin.ProgressPercent = 100;
            origin.ProgressMessage = "La sincronización espera la resolución de sus Cuentas receptoras.";
            progress.EvaluatedRecipients = targets.Count;
            progress.SynchronizationWaitingForAccounts = true;
            await _db.SaveChangesAsync(ct);
            return 0;
        }
        var taskReasonContext = OperationReasonContinuation.FromPayload(origin.PayloadJson, origin.PublicId)?.Context;

        foreach (var group in targets.GroupBy(x => x.AccountTechnicalConnectionId))
        {
            var target = group.First();
            var account = await _db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == target.AccountId
                && x.PersonId == person.Id && !x.IsDeleted, ct);
            var task = NewSynchronizationTask(person, account, target, "GovernedAccountResolveOrLink", reason, taskReasonContext);
            task.RecommendedAction = "Verificar de nuevo la identidad externa existente";
            _db.AccessRemediationTasks.Add(task);
            await _db.SaveChangesAsync(ct);
            await AccessRemediationTaskOriginRecorder.RecordAsync(_db, task, origin.Id, ct);
            await QueueSynchronizationTaskAsync(task, origin.Id, ct);
            progress.Record(task, account.Username, "ResolveIdentity", true);
        }
        foreach (var target in targets)
        {
            var account = await _db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == target.AccountId
                && x.PersonId == person.Id && !x.IsDeleted, ct);
            var task = NewSynchronizationTask(person, account, target,
                "GovernedApplicationConnectorAccountRecipientSynchronization", reason, taskReasonContext);
            task.RecommendedAction = "Consultar el acceso físico y continuar las diferencias vigentes";
            _db.AccessRemediationTasks.Add(task);
            await _db.SaveChangesAsync(ct);
            await AccessRemediationTaskOriginRecorder.RecordAsync(_db, task, origin.Id, ct);
            await QueueSynchronizationTaskAsync(task, origin.Id, ct);
            progress.Record(task, account.Username, "Synchronize", true);
        }
        origin.Status = ExecutionQueueStatuses.Completed;
        origin.FinishedAt = DateTimeOffset.UtcNow;
        origin.ProgressPercent = 100;
        origin.ProgressMessage = "Se registraron las verificaciones de identidad y las consultas físicas. Los cambios esperan todas sus consultas.";
        progress.EvaluatedRecipients = targets.Count;
        await _db.SaveChangesAsync(ct);
        return targets.Count;
    }

    private static AccessRemediationTask NewSynchronizationTask(Person person, Account account,
        AccountAccessSynchronizationTarget target, string type, string reason, OperationReasonContext? reasonContext) => new()
    {
        TaskNumber = $"SYNC-{Guid.NewGuid():N}", RemediationType = type, PersonId = person.Id,
        AccountId = account.Id, TechnicalPlatformId = account.TechnicalPlatformId,
        BusinessApplicationId = target.BusinessApplicationId,
        ConnectorId = target.ConnectorId,
        AccountTechnicalConnectionId = target.AccountTechnicalConnectionId,
        ApplicationConnectorAccountRecipientId = target.ApplicationConnectorAccountRecipientId,
        Status = AccessRemediationStatuses.PendingExecution,
        Justification = reason, Comment = reason, RequiredApprovalCount = 0, ApprovalCount = 0,
        OperationReasonContextJson = reasonContext is null ? string.Empty : OperationReasonContextStorage.Write(reasonContext),
        IsAutomatic = true, IsDryRunOnly = false
    };

    private Task<ExecutionQueueItemDto> QueueSynchronizationTaskAsync(AccessRemediationTask task, long originId, CancellationToken ct)
        => _executionQueue!.EnqueueAsync(new EnqueueExecutionRequest(ExecutionQueueTypes.AccessRemediationExecution,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: JsonSerializer.Serialize(new { accessRemediationTaskId = task.Id, isDryRun = false }),
            RequestSource: ExplicitSynchronizationSource, EntityType: nameof(AccessRemediationTask),
            InternalEntityId: task.Id, InternalParentExecutionQueueItemId: originId), ct);

    private async Task<long?> FindExplicitSynchronizationOriginAsync(long? queueId, CancellationToken ct)
    {
        if (!queueId.HasValue) return null;
        var taskId = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == queueId && x.EntityType == nameof(AccessRemediationTask))
            .Select(x => x.EntityId).SingleOrDefaultAsync(ct);
        return await (from link in _db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            join origin in _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters() on link.ExecutionQueueItemId equals origin.Id
            where !link.IsDeleted && !origin.IsDeleted && link.AccessRemediationTaskId == taskId
                && origin.RequestSource == ExplicitSynchronizationSource
            select (long?)origin.Id).SingleOrDefaultAsync(ct);
    }
}
