using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class TechnicalRelatedOperationSummaryQuery
{
    private sealed record ApplicationCompositionScopes(Dictionary<long, long[]> Roles, Dictionary<long, long[]> Permissions);

    // Sólo recorre los ancestros de los accesos de la página; no materializa el grafo global.
    private static async Task<ApplicationCompositionScopes> ApplicationScopesAsync(SataxisDbContext db, long[] applicationIds, CancellationToken ct)
    {
        var permissions = await db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking()
            .Where(item => applicationIds.Contains(item.BusinessApplicationId))
            .Select(item => new { item.Id, ApplicationId = item.BusinessApplicationId }).ToArrayAsync(ct);
        var permissionIds = permissions.Select(item => item.Id).ToArray();
        var direct = await db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.BusinessApplicationId.HasValue && applicationIds.Contains(item.BusinessApplicationId.Value))
            .Select(item => new { item.Id, ApplicationId = item.BusinessApplicationId!.Value }).ToArrayAsync(ct);
        var links = await db.TechnicalRolePermissions.IgnoreQueryFilters().AsNoTracking()
            .Where(item => permissionIds.Contains(item.TechnicalPermissionId))
            .Select(item => new { item.TechnicalRoleId, item.TechnicalPermissionId }).ToArrayAsync(ct);
        var byPermission = permissions.ToDictionary(item => item.Id, item => item.ApplicationId);
        var found = direct.Select(item => (RoleId: item.Id, item.ApplicationId))
            .Concat(links.Select(item => (RoleId: item.TechnicalRoleId, ApplicationId: byPermission[item.TechnicalPermissionId])))
            .ToHashSet();
        var frontier = found.ToArray();
        while (frontier.Length > 0)
        {
            var ids = frontier.Select(item => item.RoleId).Distinct().ToArray();
            var parents = await db.TechnicalRoleCompositions.IgnoreQueryFilters().AsNoTracking()
                .Where(item => ids.Contains(item.ContributingTechnicalRoleId))
                .Select(item => new { item.ReceivingTechnicalRoleId, item.ContributingTechnicalRoleId }).ToArrayAsync(ct);
            var next = new List<(long RoleId, long ApplicationId)>();
            var owners = frontier.ToLookup(item => item.RoleId, item => item.ApplicationId);
            foreach (var parent in parents)
                foreach (var owner in owners[parent.ContributingTechnicalRoleId])
                {
                    var pair = (RoleId: parent.ReceivingTechnicalRoleId, ApplicationId: owner);
                    if (found.Add(pair)) next.Add(pair);
                }
            frontier = next.ToArray();
        }
        return new(found.GroupBy(item => item.RoleId).ToDictionary(group => group.Key, group => group.Select(item => item.ApplicationId).ToArray()),
            permissions.ToDictionary(item => item.Id, item => new[] { item.ApplicationId }));
    }
}
