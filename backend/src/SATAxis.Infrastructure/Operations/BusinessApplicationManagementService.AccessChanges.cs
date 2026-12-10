using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    private readonly record struct AccessRoot(bool IsRole, long Id);

    private async Task<HashSet<AccessRoot>> ReadDefinitionRootsAsync(BusinessApplication application,
        SaveBusinessApplicationDefinitionRequest request, CancellationToken ct)
    {
        var applicationChangesState = (application.Status == "Active" && !application.CreationPending)
            != (request.Application.Status == "Active");
        var roles = request.Roles.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToArray();
        var permissions = request.Permissions.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToArray();
        if (!applicationChangesState && roles.Length + permissions.Length == 0) return [];

        var roleIds = await _db.TechnicalRoles.AsNoTracking()
            .Where(x => x.BusinessApplicationId == application.Id && (applicationChangesState || roles.Contains(x.PublicId)))
            .Select(x => x.Id).ToArrayAsync(ct);
        var permissionIds = await _db.TechnicalPermissions.AsNoTracking()
            .Where(x => x.BusinessApplicationId == application.Id && (applicationChangesState || permissions.Contains(x.PublicId)))
            .Select(x => x.Id).ToArrayAsync(ct);
        var affectedRoles = await new TechnicalRoleGraphResolutionService(_db).FindAffectedRolesAsync(roleIds, permissionIds, ct);
        return affectedRoles.Select(id => new AccessRoot(true, id))
            .Concat(permissionIds.Select(id => new AccessRoot(false, id))).ToHashSet();
    }

    private async Task<IReadOnlyList<long>> ReadDefinitionPopulationAsync(BusinessApplication application,
        SaveBusinessApplicationDefinitionRequest request, CancellationToken ct)
    {
        var roots = await ReadDefinitionRootsAsync(application, request, ct);
        var query = new AccessImpactPopulationQuery(_db);
        var people = new HashSet<long>();
        foreach (var root in roots)
        {
            people.UnionWith(await query.GetForTechnicalRootAsync(root.Id, root.IsRole, ct));
            var direct = DefinitionTargetChanges(PolicyAccessReconciliationScope.Empty,
                new([], root.IsRole ? [root.Id] : [], root.IsRole ? [] : [root.Id]));
            people.UnionWith(await query.GetForRecordedTechnicalTargetsAsync(root.Id, root.IsRole, direct, removal: false, ct));
        }
        return people.Order().ToArray();
    }

    private async Task<HashSet<AccessRoot>> ReadApplicationAccessCatalogAsync(long id, CancellationToken ct)
    {
        var roles = _db.TechnicalRoles.AsNoTracking().Where(x => x.BusinessApplicationId == id)
            .Select(x => new { IsRole = true, x.Id });
        var permissions = _db.TechnicalPermissions.AsNoTracking().Where(x => x.BusinessApplicationId == id)
            .Select(x => new { IsRole = false, x.Id });
        return (await roles.Concat(permissions).ToArrayAsync(ct)).Select(x => new AccessRoot(x.IsRole, x.Id)).ToHashSet();
    }

    private async Task<Dictionary<AccessRoot, PolicyAccessReconciliationScope>> ReadDefinitionTargetsAsync(long applicationId,
        IReadOnlySet<AccessRoot> roots, IReadOnlySet<AccessRoot> catalog, CancellationToken ct)
    {
        if (roots.Count == 0 || !await _db.BusinessApplications.AnyAsync(
                x => x.Id == applicationId && x.Status == "Active" && !x.CreationPending, ct)) return [];

        var roleIds = roots.Where(root => root.IsRole).Select(root => root.Id).ToArray();
        var permissionIds = roots.Where(root => !root.IsRole).Select(root => root.Id).ToArray();
        var roles = await _db.TechnicalRoles.AsNoTracking()
            .Where(x => roleIds.Contains(x.Id) && x.Status == "Active"
                && (!x.BusinessApplicationId.HasValue || _db.BusinessApplications.Any(app =>
                    app.Id == x.BusinessApplicationId && app.Status == "Active" && !app.CreationPending)))
            .Select(x => x.Id).ToArrayAsync(ct);
        var permissions = await _db.TechnicalPermissions.AsNoTracking()
            .Where(x => x.BusinessApplicationId == applicationId && permissionIds.Contains(x.Id) && x.Status == "Active")
            .Select(x => x.Id).ToArrayAsync(ct);
        var result = permissions.ToDictionary(id => new AccessRoot(false, id),
            id => new PolicyAccessReconciliationScope([], [], [id]));
        var materializer = new PolicyAccessReconciliationScopeMaterializer(_db);
        foreach (var role in roles)
        {
            var targets = await materializer.MaterializeAsync(new([role], [], []), ct);
            result[new(true, role)] = new([],
                targets.TechnicalRoleIds.Where(id => catalog.Contains(new(true, id))).ToArray(),
                targets.TechnicalPermissionIds.Where(id => catalog.Contains(new(false, id))).ToArray());
        }
        return result;
    }

    private static PolicyAccessReconciliationScope DefinitionTargetChanges(PolicyAccessReconciliationScope before,
        PolicyAccessReconciliationScope after)
    {
        var removedRoles = before.TechnicalRoleIds.Except(after.TechnicalRoleIds).ToArray();
        var removedPermissions = before.TechnicalPermissionIds.Except(after.TechnicalPermissionIds).ToArray();
        var grantedRoles = after.TechnicalRoleIds.Except(before.TechnicalRoleIds).ToArray();
        var grantedPermissions = after.TechnicalPermissionIds.Except(before.TechnicalPermissionIds).ToArray();
        return new([], removedRoles.Union(grantedRoles).Order().ToArray(), removedPermissions.Union(grantedPermissions).Order().ToArray(),
            RemovedTechnicalRoleIds: removedRoles, RemovedTechnicalPermissionIds: removedPermissions,
            GrantTechnicalRoleIds: grantedRoles, GrantTechnicalPermissionIds: grantedPermissions);
    }

    private async Task<(PolicyAccessReconciliationScope Scope, Dictionary<long, PolicyAccessReconciliationScope> People)>
        ResolveDefinitionChangesAsync(IReadOnlyDictionary<AccessRoot, PolicyAccessReconciliationScope> before,
            IReadOnlyDictionary<AccessRoot, PolicyAccessReconciliationScope> after,
            IReadOnlyDictionary<AccessRoot, IReadOnlyList<long>> previousPeople, CancellationToken ct)
    {
        var scopes = new List<PolicyAccessReconciliationScope>();
        var personScopes = new Dictionary<long, List<PolicyAccessReconciliationScope>>();
        var query = new AccessImpactPopulationQuery(_db);
        void Add(IEnumerable<long> people, PolicyAccessReconciliationScope scope)
        {
            foreach (var person in people.Distinct())
            {
                if (!personScopes.TryGetValue(person, out var list)) personScopes.Add(person, list = []);
                list.Add(scope);
            }
        }
        foreach (var root in before.Keys.Union(after.Keys))
        {
            var old = before.GetValueOrDefault(root) ?? PolicyAccessReconciliationScope.Empty;
            var next = after.GetValueOrDefault(root) ?? PolicyAccessReconciliationScope.Empty;
            var delta = DefinitionTargetChanges(old, next);
            if (!delta.HasTechnicalTargets) continue;
            scopes.Add(delta);
            var grantRoles = delta.GrantTechnicalRoleIds ?? [];
            var grantPermissions = delta.GrantTechnicalPermissionIds ?? [];
            if (grantRoles.Count + grantPermissions.Count > 0)
            {
                var people = await query.GetForTechnicalRootAsync(root.Id, root.IsRole, ct);
                var recorded = await query.GetForRecordedTechnicalTargetsAsync(root.Id, root.IsRole, delta, removal: false, ct);
                var grant = new PolicyAccessReconciliationScope([], grantRoles, grantPermissions,
                    GrantTechnicalRoleIds: grantRoles, GrantTechnicalPermissionIds: grantPermissions);
                Add(people.Concat(recorded), grant);
            }
            var removedRoles = delta.RemovedTechnicalRoleIds ?? [];
            var removedPermissions = delta.RemovedTechnicalPermissionIds ?? [];
            if (removedRoles.Count + removedPermissions.Count > 0)
            {
                var recorded = await query.GetForRecordedTechnicalTargetsAsync(root.Id, root.IsRole, delta, removal: true, ct);
                var remove = new PolicyAccessReconciliationScope([], removedRoles, removedPermissions,
                    RemovedTechnicalRoleIds: removedRoles, RemovedTechnicalPermissionIds: removedPermissions,
                    GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: []);
                Add((previousPeople.GetValueOrDefault(root) ?? []).Concat(recorded), remove);
            }
        }
        return (FormalAssignmentReconciliationCheckpointService.MergePhysicalScopes(scopes),
            personScopes.ToDictionary(pair => pair.Key, pair => FormalAssignmentReconciliationCheckpointService.MergePhysicalScopes(pair.Value)));
    }
}
