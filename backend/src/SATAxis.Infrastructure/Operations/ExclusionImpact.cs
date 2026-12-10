using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal sealed record ExclusionImpact(PolicyAccessReconciliationScope Scope, IReadOnlyDictionary<long, string> Blocked,
    IReadOnlySet<long> IncompatibleRoles)
{
    internal static async Task<ExclusionImpact> ResolveAsync(SataxisDbContext db, EffectiveAccessCalculation? calculation,
        CancellationToken ct, Func<EffectiveAccessOrigin, bool>? filter = null, string operation = TechnicalPermissionOperationTypes.Grant)
    {
        if (calculation is null) return new(PolicyAccessReconciliationScope.Empty, new Dictionary<long, string>(), new HashSet<long>());
        bool Include(EffectiveAccessOrigin origin) => origin.ParentTechnicalRoleId is null && origin.AccountId is null
            && ApplicationConnectorAccountRecipientAccessService.IsPolicyOrigin(origin) && (filter == null || filter(origin));
        var roots = calculation.Roles.Where(x => x.ExpectedOrigins.Any(Include)).ToDictionary(x => x.AccessId);
        var roles = new HashSet<long>();
        var permissions = calculation.Permissions.Where(x => x.ExpectedOrigins.Any(Include)).Select(x => x.AccessId).ToHashSet();
        var blocked = new Dictionary<long, string>();
        var incompatible = new HashSet<long>();
        if (roots.Count > 0)
        {
            var graph = await new TechnicalRoleGraphResolutionService(db).ResolveAsync(roots.Keys, operation, ct);
            foreach (var target in graph.Targets)
            {
                var isRole = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole;
                foreach (var path in target.Paths.Where(x => x.Count > 0))
                {
                    var root = path[0].TechnicalRoleId;
                    if (!roots.TryGetValue(root, out var access)) continue;
                    foreach (var origin in access.ExpectedOrigins.Where(Include))
                    {
                        if (!AccessExclusionRules.AllowsTargetPath(origin, target, path)) continue;
                        if (isRole && IncompatiblePermission(graph, target.TargetId, origin) is long permission)
                        {
                            incompatible.Add(target.TargetId);
                            blocked[permission] = calculation.Roles.FirstOrDefault(x => x.AccessId == target.TargetId)?.Name ?? access.Name;
                        }
                        (isRole ? roles : permissions).Add(target.TargetId);
                    }
                }
            }
        }
        return new(new([], roles.ToArray(), permissions.ToArray()), blocked, incompatible);
    }

    internal static long? IncompatiblePermission(TechnicalRoleResolution graph, long physicalRoleId, EffectiveAccessOrigin origin)
    {
        if (origin.ExcludedPermissions is not { Count: > 0 } excluded) return null;
        return graph.EffectiveCapabilities.Where(c => excluded.Contains(c.TechnicalPermissionId)
            && c.Paths.Any(path => path.Count > 0 && path.Any(s => s.TechnicalRoleId == physicalRoleId)))
            .Select(c => (long?)c.TechnicalPermissionId).FirstOrDefault();
    }

    internal static PolicyAccessReconciliationScope Delta(PolicyAccessReconciliationScope before,
        PolicyAccessReconciliationScope after)
    {
        var addRoles = after.TechnicalRoleIds.Except(before.TechnicalRoleIds).ToArray();
        var removeRoles = before.TechnicalRoleIds.Except(after.TechnicalRoleIds).ToArray();
        var addPermissions = after.TechnicalPermissionIds.Except(before.TechnicalPermissionIds).ToArray();
        var removePermissions = before.TechnicalPermissionIds.Except(after.TechnicalPermissionIds).ToArray();
        return new([], [.. addRoles, .. removeRoles], [.. addPermissions, .. removePermissions],
            RemovedTechnicalRoleIds: removeRoles, RemovedTechnicalPermissionIds: removePermissions,
            GrantTechnicalRoleIds: addRoles, GrantTechnicalPermissionIds: addPermissions, ReconcileAccountSelection: true);
    }
}
