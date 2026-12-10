using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

internal sealed partial class TechnicalRolePackagePreflightService
{
    internal async Task<IReadOnlyList<string>> ValidateTaskAsync(AccessRemediationTask task,
        bool requireVerifiedIdentity, CancellationToken cancellationToken)
    {
        if (task.RemediationType == AccessRemediationTypes.RecipientClosureVerification)
        {
            if (task.PersonId is not long owner || task.TechnicalRoleId.HasValue && task.TechnicalPermissionId.HasValue)
                return ["La consulta de cierre debe identificar una Persona y un alcance físico válido."];
            var issue = await new PolicyAccessReconciliationExecutionScopeService(db)
                .ValidateAsync(task, owner, TechnicalPermissionOperationTypes.Query, cancellationToken);
            return issue is null ? [] : [issue];
        }
        if (!task.TechnicalRoleId.HasValue && !task.TechnicalPermissionId.HasValue) return [];
        var currentWorkflow = await db.ApprovalWorkflows.AsNoTracking().Where(workflow => workflow.SourceType == "Access"
                    && workflow.SourceId == task.PublicId && workflow.IsCurrent)
                .OrderByDescending(workflow => workflow.Id).FirstOrDefaultAsync(cancellationToken);
        if (currentWorkflow?.Resolution?.BlockReason is { } blocked) return [blocked];
        var policyIssue = await AccessApprovalPolicyValidity.CheckAsync(db,
            AccessApprovalPolicyState.From(task), currentWorkflow, cancellationToken);
        if (policyIssue is not null) return [policyIssue];
        if (!await AccessApprovalPolicyValidity.HasContextualAuthorizationAsync(db, task, currentWorkflow, cancellationToken))
            return ["La solicitud todavía tiene decisiones de aprobación pendientes."];
        var hasCompletedAuthorization = AccessApprovalPolicyValidity.HasCompletedAuthorization(AccessApprovalPolicyState.From(task), currentWorkflow);
        var configuredCount = currentWorkflow?.Resolution is not null ? currentWorkflow.Levels.Count : task.RequiredApprovalCount;
        var roots = AccessImpactService.ReadRequestedTechnicalRoleIds(task.EffectiveOperationSnapshotJson);
        var hasLogicalRoot = roots.Count > 0 && await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(role => roots.Contains(role.Id) && role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer, cancellationToken);
        if (task.PersonId is not long personId)
            return hasLogicalRoot ? ["La tarea no conserva la Persona necesaria para validar el contenedor."] : [];
        var operation = task.RemediationType.EndsWith("Revoke", StringComparison.Ordinal)
            ? TechnicalPermissionOperationTypes.Revoke : TechnicalPermissionOperationTypes.Grant;
        var issues = new List<string>();
        if (hasLogicalRoot)
        {
            var resolution = await new TechnicalRoleGraphResolutionService(db).ResolveAsync(roots, operation, cancellationToken);
            issues.AddRange((await ValidateAsync(personId, resolution, requireVerifiedIdentity, cancellationToken))
                .Select(issue => issue.Message));
            if (!hasCompletedAuthorization)
            {
                var governance = new AccessGovernancePolicyService(db);
                var policy = task.TechnicalRoleId is long roleId
                    ? await governance.ResolveForTechnicalRoleAsync(roleId, operation, cancellationToken)
                    : await governance.ResolveForTechnicalPermissionAsync(task.TechnicalPermissionId!.Value, operation, cancellationToken);
                var frozenPolicies = task.GovernancePolicyIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!frozenPolicies.SetEquals(policy.PolicyIds.Select(id => id.ToString()))
                    || configuredCount != policy.RequiredApprovalCount
                    || task.RequiresJustification != policy.RequiresJustification || task.RequiresEvidence != policy.RequiresEvidence)
                    issues.Add("Las políticas del contenedor cambiaron después de planificar la tarea. Debe recalcularse su gobierno y obtener las aprobaciones vigentes antes de ejecutar.");
            }
        }
        // Las bajas y los reintentos conservan candidatos físicos en el origen. No reconstruir
        // su paquete desde una raíz que pudo cambiar o desaparecer después de la solicitud.
        var scopes = await new PolicyAccessReconciliationExecutionScopeService(db)
            .ReadAuthorizedTaskScopesAsync(task, personId, operation, cancellationToken);
        var synchronization = scopes.Any(scope => scope.SynchronizationTargets is not null)
            ? await ExplicitAccessSynchronizationAuthority.FindAsync(db, task, cancellationToken) : null;
        foreach (var scope in scopes)
            issues.AddRange((await ValidateFrozenScopeAsync(personId, scope, requireVerifiedIdentity, cancellationToken,
                synchronization?.OriginId)).Select(issue => issue.Message));
        if (!hasLogicalRoot && operation == TechnicalPermissionOperationTypes.Revoke && !hasCompletedAuthorization)
        {
            var sources = AccessImpactService.DeserializeAssignmentSources(task.AssignmentSourcesSnapshotJson);
            if (sources.Any(source => source.RequestedTechnicalRoleId.HasValue || !string.IsNullOrWhiteSpace(source.ResolutionPathsJson)))
            {
                var historical = await new AccessGovernancePolicyService(db).ResolveForHistoricalTaskAsync(task,
                    sources, personId, null, cancellationToken);
                var policy = historical.Policy;
                var frozenPolicies = task.GovernancePolicyIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!frozenPolicies.SetEquals(policy.PolicyIds.Select(id => id.ToString()))
                    || configuredCount != policy.RequiredApprovalCount
                    || task.RequiresJustification != policy.RequiresJustification || task.RequiresEvidence != policy.RequiresEvidence)
                    issues.Add("Las políticas de las causas históricas del contenedor cambiaron. Debe recalcularse el gobierno de la baja antes de ejecutar.");
            }
        }
        return issues.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    internal async Task<IReadOnlyList<TechnicalRolePackageIssue>> ValidateFrozenScopeAsync(long personId,
        PolicyAccessReconciliationScope scope, bool requireVerifiedIdentity, CancellationToken cancellationToken,
        long? explicitSynchronizationOriginId = null)
    {
        if (scope.RequestedTechnicalRoleIds.Count > 0 || (scope.RemovedRequestedTechnicalRoleIds?.Count ?? 0) > 0)
            throw new InvalidOperationException("El paquete debe conservar sus destinos físicos antes de validarse.");
        var roleIds = scope.TechnicalRoleIds.Distinct().ToArray();
        var permissionIds = scope.TechnicalPermissionIds.Distinct().ToArray();
        if (await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().CountAsync(role => roleIds.Contains(role.Id)
                && !role.IsDeleted && role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement, cancellationToken) != roleIds.Length
            || await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().CountAsync(permission => permissionIds.Contains(permission.Id)
                && !permission.IsDeleted, cancellationToken) != permissionIds.Length)
            return [new("El paquete conserva destinos físicos que ya no están disponibles; debe revisarse su definición antes de ejecutar.")];
        var destinations = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => roleIds.Contains(role.Id))
            .Select(role => new { ApplicationId = role.BusinessApplicationId, ConnectorId = role.ConnectorId }).ToListAsync(cancellationToken);
        destinations.AddRange(await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(permission => permissionIds.Contains(permission.Id))
            .Select(permission => new { ApplicationId = (long?)permission.BusinessApplicationId, ConnectorId = (long?)permission.ConnectorId })
            .ToListAsync(cancellationToken));
        if (destinations.Distinct().Count() <= 1) return [];

        var calculation = await new EffectiveAccessCalculationService(db).CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo calcular el acceso esperado para validar el paquete.");
        var rootAccess = calculation.Roles.Where(access => access.ExpectedOrigins.Any(origin => !origin.ParentTechnicalRoleId.HasValue))
            .ToDictionary(access => access.AccessId);
        var graph = new TechnicalRoleGraphResolutionService(db);
        var roots = await graph.FindContributingRootsAsync(rootAccess.Keys, roleIds, permissionIds, cancellationToken);
        var expectedTargets = roots.Length == 0 ? []
            : (await graph.ResolveAsync(roots, TechnicalPermissionOperationTypes.Grant, cancellationToken)).Targets;
        var permissions = calculation.Permissions.ToDictionary(access => access.AccessId);
        bool Applies(EffectiveAccessOrigin origin, long? accountId) =>
            (!accountId.HasValue || !origin.AccountId.HasValue || origin.AccountId == accountId)
            && (scope.AccountIds is null || !origin.AccountId.HasValue || scope.AccountIds.Contains(origin.AccountId.Value));
        bool Expected(string kind, long id, long? accountId) =>
            kind == TechnicalRoleResolvedKinds.TechnicalPermission
                && permissions.TryGetValue(id, out var permission)
                && permission.ExpectedOrigins.Any(origin => !origin.ParentTechnicalRoleId.HasValue && Applies(origin, accountId))
            || expectedTargets.Where(target => target.TargetKind == kind && target.TargetId == id)
                .SelectMany(target => target.Paths).Where(path => path.Count > 0)
                .Any(path => rootAccess[path[0].TechnicalRoleId].ExpectedOrigins.Any(origin => !origin.ParentTechnicalRoleId.HasValue && Applies(origin, accountId)));

        var grants = roleIds.Where(id => (scope.GrantTechnicalRoleIds?.Contains(id) ?? true)
                && Expected(TechnicalRoleResolvedKinds.TechnicalRole, id, null))
            .Select(id => new TechnicalRoleResolvedTarget(TechnicalRoleResolvedKinds.TechnicalRole, id, []))
            .Concat(permissionIds.Where(id => (scope.GrantTechnicalPermissionIds?.Contains(id) ?? true)
                && Expected(TechnicalRoleResolvedKinds.TechnicalPermission, id, null))
                .Select(id => new TechnicalRoleResolvedTarget(TechnicalRoleResolvedKinds.TechnicalPermission, id, []))).ToArray();
        var removals = roleIds.Where(id => scope.ReconcileRemovedTargets || scope.RemovedTechnicalRoleIds?.Contains(id) == true)
            .Select(id => new TechnicalRoleResolvedTarget(TechnicalRoleResolvedKinds.TechnicalRole, id, []))
            .Concat(permissionIds.Where(id => scope.ReconcileRemovedTargets || scope.RemovedTechnicalPermissionIds?.Contains(id) == true)
                .Select(id => new TechnicalRoleResolvedTarget(TechnicalRoleResolvedKinds.TechnicalPermission, id, [])));
        var observedAccesses = await (from assignment in db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where !assignment.IsDeleted && account.PersonId == personId && roleIds.Contains(assignment.TechnicalRoleId)
            select new ObservedPackageAccess(TechnicalRoleResolvedKinds.TechnicalRole, assignment.TechnicalRoleId, account.Id,
                assignment.ObservedState == TechnicalAccessAssignmentStates.Absent && (assignment.LastObservedAt.HasValue || assignment.LastVerifiedAt.HasValue)))
            .ToListAsync(cancellationToken);
        observedAccesses.AddRange(await (from assignment in db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where !assignment.IsDeleted && account.PersonId == personId && permissionIds.Contains(assignment.TechnicalPermissionId)
            select new ObservedPackageAccess(TechnicalRoleResolvedKinds.TechnicalPermission, assignment.TechnicalPermissionId, account.Id,
                assignment.ObservedState == TechnicalAccessAssignmentStates.Absent && (assignment.LastObservedAt.HasValue || assignment.LastVerifiedAt.HasValue)))
            .ToListAsync(cancellationToken));
        var revokesByAccount = new Dictionary<long, List<TechnicalRoleResolvedTarget>>();
        var unresolvedRevocations = new List<TechnicalRoleResolvedTarget>();
        var issues = new List<TechnicalRolePackageIssue>();
        foreach (var target in removals)
        {
            var candidates = observedAccesses.Where(access => access.Kind == target.TargetKind && access.Id == target.TargetId
                && (scope.AccountIds is null || scope.AccountIds.Contains(access.AccountId))).ToArray();
            if (candidates.Length == 0 && !Expected(target.TargetKind, target.TargetId, null)) unresolvedRevocations.Add(target);
            foreach (var observed in candidates)
            {
                if (observed.ConfirmedAbsent) continue;
                if (Expected(target.TargetKind, target.TargetId, observed.AccountId)) continue;
                var roleId = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole ? (long?)target.TargetId : null;
                var permissionId = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission ? (long?)target.TargetId : null;
                if ((await SharedPhysicalAccessRequirement.FindAsync(db, observed.AccountId, roleId, permissionId, cancellationToken)).Length > 0) continue;
                if (!revokesByAccount.TryGetValue(observed.AccountId, out var targets))
                    revokesByAccount[observed.AccountId] = targets = [];
                targets.Add(target);
            }
        }
        // Comprobar también la Cuenta observada, no sólo el receptor que hoy figura seleccionado.
        foreach (var (accountId, targets) in revokesByAccount)
            issues.AddRange(await ValidateAsync(personId, new(TechnicalPermissionOperationTypes.Revoke, "", [], targets.Distinct().ToArray(), [], []),
                requireVerifiedIdentity, cancellationToken, [accountId], explicitSynchronizationOriginId));
        issues.AddRange(await ValidateAsync(personId, new(TechnicalPermissionOperationTypes.Revoke, "", [], unresolvedRevocations, [], []),
            requireVerifiedIdentity, cancellationToken, scope.AccountIds));
        issues.AddRange(await ValidateAsync(personId, new(TechnicalPermissionOperationTypes.Grant, "", [], grants, [], []),
            requireVerifiedIdentity, cancellationToken, scope.AccountIds, preparedScope: scope));
        return issues.Distinct().OrderBy(issue => issue.Message, StringComparer.Ordinal).ToArray();
    }

    private sealed record ObservedPackageAccess(string Kind, long Id, long AccountId, bool ConfirmedAbsent);
}
