using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Materializa candidatos físicos sin depender del servicio de tareas o de su despacho.</summary>
internal sealed class PolicyAccessReconciliationScopeMaterializer(SataxisDbContext db)
{
    public async Task<PolicyAccessReconciliationScope> MaterializeAsync(
        PolicyAccessReconciliationScope scope, CancellationToken cancellationToken)
    {
        Validate(scope);
        var roles = scope.TechnicalRoleIds.ToHashSet();
        var permissions = scope.TechnicalPermissionIds.ToHashSet();
        var publicRoots = scope.RequestedTechnicalRoleIds.Distinct().ToArray();
        var roots = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => publicRoots.Contains(x.Id) && !x.IsDeleted)
            .Where(x => x.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                || x.Connector != null && !x.Connector.IsDeleted)
            .Select(x => new { x.Id, x.Status })
            .ToArrayAsync(cancellationToken);
        if (roots.Length != publicRoots.Length)
            throw new InvalidOperationException("No se pudieron resolver todos los Roles Técnicos del alcance.");
        foreach (var group in roots.GroupBy(x => x.Status == "Active"
                     ? TechnicalPermissionOperationTypes.Grant : TechnicalPermissionOperationTypes.Revoke))
        {
            var resolution = await new TechnicalRoleGraphResolutionService(db)
                .ResolveAsync(group.Select(x => x.Id), group.Key, cancellationToken);
            foreach (var target in resolution.Targets)
            {
                if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole) roles.Add(target.TargetId);
                else if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission) permissions.Add(target.TargetId);
            }
        }
        if (await db.TechnicalRoles.IgnoreQueryFilters().CountAsync(x => roles.Contains(x.Id) && !x.IsDeleted, cancellationToken) != roles.Count
            || await db.TechnicalPermissions.IgnoreQueryFilters().CountAsync(x => permissions.Contains(x.Id) && !x.IsDeleted, cancellationToken) != permissions.Count)
            throw new InvalidOperationException("No se pudieron resolver todos los destinos físicos del alcance.");
        if (scope.GrantTechnicalRoleIds?.Any(x => x <= 0 || !roles.Contains(x)) == true
            || scope.GrantTechnicalPermissionIds?.Any(x => x <= 0 || !permissions.Contains(x)) == true)
            throw new InvalidOperationException("Los candidatos de otorgamiento exceden los destinos afectados por el cambio.");
        var removed = scope.ReconcileRemovedTargets
            ? new PolicyAccessReconciliationScope([], roles.ToArray(), permissions.ToArray())
            : await MaterializeRemovedAsync(scope, cancellationToken);
        if (removed.TechnicalRoleIds.Except(roles).Any() || removed.TechnicalPermissionIds.Except(permissions).Any())
            throw new InvalidOperationException("Los candidatos de retiro exceden los destinos afectados por el cambio.");
        return scope with { RequestedTechnicalRoleIds = [], TechnicalRoleIds = roles.Order().ToArray(),
            TechnicalPermissionIds = permissions.Order().ToArray(), RemovedRequestedTechnicalRoleIds = [],
            RemovedTechnicalRoleIds = removed.TechnicalRoleIds, RemovedTechnicalPermissionIds = removed.TechnicalPermissionIds };
    }

    private async Task<PolicyAccessReconciliationScope> MaterializeRemovedAsync(
        PolicyAccessReconciliationScope scope, CancellationToken cancellationToken)
    {
        if ((scope.RemovedRequestedTechnicalRoleIds?.Count ?? 0) == 0)
            return new([], scope.RemovedTechnicalRoleIds ?? [], scope.RemovedTechnicalPermissionIds ?? []);
        return await MaterializeAsync(new(scope.RemovedRequestedTechnicalRoleIds!,
            scope.RemovedTechnicalRoleIds ?? [], scope.RemovedTechnicalPermissionIds ?? []), cancellationToken);
    }

    public async Task<TechnicalRoleResolution?> ResolveRolesAsync(IEnumerable<long> requestedRoleIds,
        long businessApplicationId, long technicalPlatformId, string operationType,
        CancellationToken cancellationToken, bool strict = false, long? connectorId = null,
        RecipientWorkspaceAccessCatalog? readCatalog = null)
    {
        var requested = requestedRoleIds.Distinct().Order().ToArray();
        if (requested.Length == 0) return null;
        if (requested.Any(x => x <= 0))
            throw new InvalidOperationException("Los Roles Técnicos solicitados deben ser válidos.");
        if (string.IsNullOrWhiteSpace(operationType))
            throw new InvalidOperationException("Debe indicar la operación que se desea resolver.");
        var isRevoke = string.Equals(operationType.Trim(), TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase);
        var activeRoleIds = readCatalog is null || !RecipientWorkspaceAccessCatalog.FitsLookup(requested.Length) ? (await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => requested.Contains(role.Id) && !role.IsDeleted
                && (role.Status == "Active" || isRevoke)
                && (role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                    || role.BusinessApplicationId == businessApplicationId && role.Connector != null
                    && !role.Connector.IsDeleted && role.Connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId))
            .Select(role => role.Id).ToListAsync(cancellationToken)).ToHashSet()
            : (await readCatalog.ReadAsync(true, requested, cancellationToken))
                .Where(role => (role.ActiveRole || isRevoke)
                    && (role.LogicalContainer
                        || role.ApplicationId == businessApplicationId && role.ConnectorId.HasValue
                        && !role.ConnectorDeleted && role.PlatformId == technicalPlatformId))
                .Select(role => role.Id).ToHashSet();
        if (strict && requested.Any(x => !activeRoleIds.Contains(x)))
            throw new InvalidOperationException("Un Rol Técnico del alcance no está disponible para su resolución.");
        requested = requested.Where(activeRoleIds.Contains).ToArray();
        if (requested.Length == 0) return null;
        var resolution = readCatalog is null
            ? await new TechnicalRoleGraphResolutionService(db).ResolveAsync(requested, operationType, cancellationToken)
            : await readCatalog.ResolveRoleGraphAsync(requested, operationType, cancellationToken);
        var roleTargetIds = resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole)
            .Select(target => target.TargetId).ToArray();
        var permissionTargetIds = resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission)
            .Select(target => target.TargetId).Concat(resolution.EffectiveCapabilities.Select(capability => capability.TechnicalPermissionId))
            .Distinct().ToArray();
        var localRoleIds = readCatalog is null || !RecipientWorkspaceAccessCatalog.FitsLookup(roleTargetIds.Length) ? (await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => roleTargetIds.Contains(role.Id) && !role.IsDeleted && role.BusinessApplicationId == businessApplicationId
                && (!connectorId.HasValue || role.ConnectorId == connectorId.Value)
                && role.Connector != null && !role.Connector.IsDeleted
                && role.Connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId)
            .Select(role => role.Id).ToListAsync(cancellationToken)).ToHashSet()
            : (await readCatalog.ReadAsync(true, roleTargetIds, cancellationToken))
                .Where(InScope).Select(role => role.Id).ToHashSet();
        var localPermissionIds = readCatalog is null || !RecipientWorkspaceAccessCatalog.FitsLookup(permissionTargetIds.Length) ? (await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(permission => permissionTargetIds.Contains(permission.Id) && !permission.IsDeleted
                && permission.BusinessApplicationId == businessApplicationId && permission.Connector != null && !permission.Connector.IsDeleted
                && (!connectorId.HasValue || permission.ConnectorId == connectorId.Value)
                && permission.Connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId)
            .Select(permission => permission.Id).ToListAsync(cancellationToken)).ToHashSet()
            : (await readCatalog.ReadAsync(false, permissionTargetIds, cancellationToken))
                .Where(InScope).Select(permission => permission.Id).ToHashSet();
        var localRoots = resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                ? localRoleIds.Contains(target.TargetId) : localPermissionIds.Contains(target.TargetId))
            .SelectMany(target => target.Paths).Where(path => path.Count > 0).Select(path => path[0].TechnicalRoleId)
            .Distinct().Order().ToArray();
        if (localRoots.Length == 0) return null;
        if (!localRoots.SequenceEqual(resolution.RequestedRoleIds))
            resolution = readCatalog is null
                ? await new TechnicalRoleGraphResolutionService(db).ResolveAsync(localRoots, operationType, cancellationToken)
                : await readCatalog.ResolveRoleGraphAsync(localRoots, operationType, cancellationToken);
        // Expandir una raíz global no autoriza entregar los objetivos de B al receptor de A.
        // Conservar la huella del grafo completo: el Worker reconstruye las mismas raíces.
        return resolution with
        {
            Targets = resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                ? localRoleIds.Contains(target.TargetId) : localPermissionIds.Contains(target.TargetId)).ToArray(),
            EffectiveCapabilities = resolution.EffectiveCapabilities.Where(capability => localPermissionIds.Contains(capability.TechnicalPermissionId)).ToArray()
        };

        bool InScope(RecipientWorkspaceAccessCatalog.Entry row) => row.ApplicationId == businessApplicationId
            && row.ConnectorId.HasValue && !row.ConnectorDeleted && row.PlatformId == technicalPlatformId
            && (!connectorId.HasValue || row.ConnectorId == connectorId.Value);
    }

    private static void Validate(PolicyAccessReconciliationScope scope)
    {
        if (scope.RequestedTechnicalRoleIds is null || scope.TechnicalRoleIds is null || scope.TechnicalPermissionIds is null
            || scope.RequestedTechnicalRoleIds.Concat(scope.TechnicalRoleIds).Concat(scope.TechnicalPermissionIds)
                .Concat(scope.RemovedRequestedTechnicalRoleIds ?? []).Concat(scope.RemovedTechnicalRoleIds ?? [])
                .Concat(scope.RemovedTechnicalPermissionIds ?? []).Concat(scope.AccountIds ?? []).Any(x => x <= 0))
            throw new InvalidOperationException("El alcance de reconciliación contiene destinos inválidos.");
    }
}
