using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class ContextualApproverResolver
{
    // Las altas hijas reservadas durante la validación se revierten junto con
    // el savepoint. La propuesta de Aplicación sólo conserva destinos estables.
    internal async Task<IReadOnlyList<ModelApprovalTargetScope>> CaptureTechnicalTargetsAsync(
        IReadOnlyList<ExecutionQueueItem> jobs, CancellationToken ct)
    {
        var changes = jobs.Where(job => job.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission))
            .Select(ReadTechnicalChange).ToArray();
        var roles = changes.Where(change => change.EntityType == nameof(TechnicalRole)).ToDictionary(change => change.Id);
        var permissions = changes.Where(change => change.EntityType == nameof(TechnicalPermission)).ToDictionary(change => change.Id);
        var fixedTargets = new Dictionary<ModelChangePolicyScope, HashSet<ModelApprovalTechnicalTarget>?>();
        var proposedRoles = new Dictionary<long, HashSet<ModelApprovalTechnicalTarget>?>();
        var graph = new TechnicalRoleGraphResolutionService(db);

        async Task<bool> AddReferencesAsync(HashSet<ModelApprovalTechnicalTarget> result, IEnumerable<long> roleIds,
            IEnumerable<long> permissionIds, bool proposed)
        {
            foreach (var id in roleIds.Distinct())
            {
                if (proposed && roles.TryGetValue(id, out var change))
                {
                    if (!proposedRoles.TryGetValue(id, out var targets))
                    {
                        proposedRoles[id] = null;
                        targets = new();
                        if (!await AddRootAsync(targets, change, true)) return false;
                        proposedRoles[id] = targets;
                    }
                    if (targets is not { Count: > 0 }) return false;
                    result.UnionWith(targets);
                }
                else
                {
                    var destinations = await graph.ResolveDestinationsAsync([id], ct);
                    if (!destinations.TryGetValue(id, out var targets) || targets.Count == 0) return false;
                    result.UnionWith(targets.Select(target => new ModelApprovalTechnicalTarget(target.ApplicationId, target.ConnectorId)));
                }
            }
            foreach (var id in permissionIds.Distinct())
            {
                if (proposed && permissions.TryGetValue(id, out var change))
                {
                    if (!AddPhysicalTarget(result, change.After)) return false;
                }
                else
                {
                    var target = await db.TechnicalPermissions.AsNoTracking().Where(x => x.Id == id)
                        .Select(x => new ModelApprovalTechnicalTarget(x.BusinessApplicationId, x.ConnectorId)).SingleOrDefaultAsync(ct);
                    if (target is null) return false;
                    result.Add(target);
                }
            }
            return true;
        }

        async Task<bool> AddRootAsync(HashSet<ModelApprovalTechnicalTarget> targets, TechnicalChange change, bool proposed)
        {
            var snapshot = proposed ? change.After : change.Before;
            if (snapshot is null) return false;
            if (change.EntityType == nameof(TechnicalPermission)
                || snapshot.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement)
                return AddPhysicalTarget(targets, snapshot);
            return await AddReferencesAsync(targets, RoleReferences(snapshot), PermissionReferences(snapshot), proposed);
        }

        foreach (var change in changes)
        foreach (var operation in change.Operations)
        {
            var scope = new ModelChangePolicyScope(change.EntityType, operation);
            if (!fixedTargets.TryGetValue(scope, out var destinations))
                fixedTargets.Add(scope, destinations = new());
            if (destinations is null) continue;

            var targets = new HashSet<ModelApprovalTechnicalTarget>();
            var resolved = operation == ExecutionOperationTypes.ChangeTechnicalComposition
                ? await AddReferencesAsync(targets, RoleReferences(change.Before).Except(RoleReferences(change.After)),
                        PermissionReferences(change.Before).Except(PermissionReferences(change.After)), false)
                    && await AddReferencesAsync(targets, RoleReferences(change.After).Except(RoleReferences(change.Before)),
                        PermissionReferences(change.After).Except(PermissionReferences(change.Before)), true)
                : await AddRootAsync(targets, change, operation == ExecutionOperationTypes.Create);
            if (resolved && targets.Count > 0) destinations.UnionWith(targets);
            else fixedTargets[scope] = null;
        }
        return fixedTargets.OrderBy(pair => pair.Key.Key, StringComparer.Ordinal)
            .Select(pair => new ModelApprovalTargetScope(pair.Key,
                pair.Value?.OrderBy(target => target.ApplicationId).ThenBy(target => target.ConnectorId).ToArray() ?? []))
            .ToArray();
    }

    private static TechnicalChange ReadTechnicalChange(ExecutionQueueItem job)
    {
        using var payload = JsonDocument.Parse(job.PayloadJson);
        var operations = payload.RootElement.GetProperty("operationTypes").Deserialize<string[]>()!;
        return new(job.EntityType, job.EntityId.GetValueOrDefault(), operations,
            Read<TechnicalRoleSnapshot>(payload.RootElement, "beforeJson"), Read<TechnicalRoleSnapshot>(payload.RootElement, "afterJson"));
    }

    private static IEnumerable<long> RoleReferences(TechnicalRoleSnapshot? snapshot) =>
        snapshot?.RoleRelations?.Select(relation => relation.ContributingTechnicalRoleId) ?? [];

    private static IEnumerable<long> PermissionReferences(TechnicalRoleSnapshot? snapshot) => snapshot?.TechnicalPermissionIds ?? [];

    private static bool AddPhysicalTarget(HashSet<ModelApprovalTechnicalTarget> targets, TechnicalRoleSnapshot? snapshot)
    {
        if (snapshot?.BusinessApplicationId is not > 0 || snapshot.ConnectorId is not > 0) return false;
        targets.Add(new(snapshot.BusinessApplicationId.Value, snapshot.ConnectorId.Value));
        return true;
    }

    private sealed record TechnicalChange(string EntityType, long Id, string[] Operations, TechnicalRoleSnapshot? Before, TechnicalRoleSnapshot? After);
}
