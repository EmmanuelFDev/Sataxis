using SATAxis.Application.Auth;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal static class SysSecurityLifecycleRules
{
    public static async Task<bool> HasEffectiveAdministratorAfterAsync(
        IApplicationDataSession data,
        IReadOnlyCollection<long>? removedUserRoleIds = null,
        IReadOnlyCollection<(long SysUserId, long SysRoleId)>? addedUserRoles = null,
        IReadOnlyCollection<long>? removedUserGroupIds = null,
        IReadOnlyCollection<(long SysUserId, long SysGroupId)>? addedUserGroups = null,
        IReadOnlyCollection<long>? removedGroupRoleIds = null,
        IReadOnlyCollection<(long SysGroupId, long SysRoleId)>? addedGroupRoles = null,
        IReadOnlyCollection<long>? excludedSysUserIds = null,
        IReadOnlyCollection<long>? excludedSysGroupIds = null,
        CancellationToken cancellationToken = default,
        (long RoleId, bool IsActive, IReadOnlyCollection<string> Permissions)? changedRole = null
    )
    {
        var excludedUsers = (excludedSysUserIds ?? []).ToHashSet();
        var activeUsers = (await data.Query<SysUser>().Where(user => user.IsActive && !excludedUsers.Contains(user.Id))
            .Select(user => user.Id).ToListAsync(cancellationToken)).ToHashSet();
        if (activeUsers.Count == 0) return false;

        var activeRoles = data.Query<SysRole>().Where(role => role.IsActive && !role.CreationPending);
        var recovery = SecurityAdministrationPermissions.RecoveryGrants.ToArray();
        var grants = await (from role in activeRoles
            join grant in data.QueryAll<SysRoleResourcePermission>() on role.Id equals grant.SysRoleId
            where recovery.Contains(grant.PermissionKey)
            select new { grant.SysRoleId, grant.PermissionKey }).ToListAsync(cancellationToken);
        var grantsByRole = grants.GroupBy(grant => grant.SysRoleId)
            .ToDictionary(group => group.Key, group => group.Select(grant => grant.PermissionKey).ToArray());
        if (changedRole is { } change)
        {
            if (change.IsActive) grantsByRole[change.RoleId] = change.Permissions.Intersect(recovery, StringComparer.Ordinal).ToArray();
            else grantsByRole.Remove(change.RoleId);
        }
        var roleIds = grantsByRole.Keys.ToArray();
        if (roleIds.Length == 0) return false;

        var removedDirect = (removedUserRoleIds ?? []).ToHashSet();
        var direct = (await data.Query<SysUserRole>().Where(link => roleIds.Contains(link.SysRoleId) && !removedDirect.Contains(link.Id))
            .Select(link => new { link.SysUserId, link.SysRoleId }).ToListAsync(cancellationToken))
            .Select(link => (link.SysUserId, link.SysRoleId));
        var assignments = direct.Concat(addedUserRoles ?? []).ToList();

        // Sólo se cuentan asignaciones que pueden recuperarse dentro de SATAxis.
        var excludedGroups = (excludedSysGroupIds ?? []).ToHashSet();
        var internalGroups = data.Query<SysGroup>()
            .Where(group => group.IsActive && group.GroupSource == SysGroupSources.Internal && !excludedGroups.Contains(group.Id));
        var internalGroupIds = (await internalGroups.Select(group => group.Id).ToListAsync(cancellationToken)).ToHashSet();
        var removedGroupRoles = (removedGroupRoleIds ?? []).ToHashSet();
        var groupRoles = (await data.Query<SysGroupRole>().Where(link => roleIds.Contains(link.SysRoleId)
            && !removedGroupRoles.Contains(link.Id) && internalGroupIds.Contains(link.SysGroupId))
            .Select(link => new { link.SysGroupId, link.SysRoleId }).ToListAsync(cancellationToken))
            .Select(link => (link.SysGroupId, link.SysRoleId))
            .Concat((addedGroupRoles ?? []).Where(link => internalGroupIds.Contains(link.SysGroupId)))
            .ToLookup(link => link.SysGroupId, link => link.SysRoleId);

        var groupsWithGrants = groupRoles.Select(group => group.Key).ToArray();
        var removedMemberships = (removedUserGroupIds ?? []).ToHashSet();
        var memberships = (await data.Query<SysUserGroup>().Where(link => link.Source == SysGroupSources.Internal
            && groupsWithGrants.Contains(link.SysGroupId) && !removedMemberships.Contains(link.Id))
            .Select(link => new { link.SysUserId, link.SysGroupId }).ToListAsync(cancellationToken))
            .Select(link => (link.SysUserId, link.SysGroupId)).Concat(addedUserGroups ?? []);
        assignments.AddRange(memberships.SelectMany(link => groupRoles[link.SysGroupId].Select(roleId => (link.SysUserId, roleId))));

        return assignments.Where(link => activeUsers.Contains(link.SysUserId) && grantsByRole.ContainsKey(link.SysRoleId))
            .GroupBy(link => link.SysUserId)
            .Any(links => recovery.All(links.SelectMany(link => grantsByRole[link.SysRoleId]).ToHashSet(StringComparer.Ordinal).Contains));
    }
}
