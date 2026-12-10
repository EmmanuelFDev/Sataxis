using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Comprueba los Roles y permisos vigentes, sin confiar en una entrega ni en claims antiguos.</summary>
internal sealed class NotificationAccessPolicy(SataxisDbContext db, ICurrentSysUserService? current = null)
{
    internal async Task<List<SysRole>> RolesAsync(long userId, CancellationToken ct, bool requireExternalRoleClaim = true,
        IReadOnlyCollection<string>? verifiedExternalGroups = null, bool loadTaskPermissions = true)
    {
        var user = await db.SysUsers.AsNoTracking().SingleOrDefaultAsync(user => user.Id == userId && user.IsActive, ct);
        foreach (var entry in db.ChangeTracker.Entries<SysUser>().Where(entry => entry.Entity.Id == userId && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            user = entry.State != EntityState.Deleted && entry.Entity.IsActive && !entry.Entity.IsDeleted ? entry.Entity : null;
        if (user is null) return [];

        var externalAccounts = (verifiedExternalGroups ?? await DirectoryAuthorizationSessions.ForActorAsync(db, user, current, ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groupIds = (await db.SysUserGroups.AsNoTracking()
            .Where(member => member.SysUserId == userId && member.Source == SysGroupSources.Internal)
            .Select(member => member.SysGroupId).ToArrayAsync(ct)).ToHashSet();
        foreach (var entry in db.ChangeTracker.Entries<SysUserGroup>().Where(entry => entry.Entity.SysUserId == userId && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            groupIds.Remove(entry.Entity.SysGroupId);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted && entry.Entity.Source == SysGroupSources.Internal)
                groupIds.Add(entry.Entity.SysGroupId);
        }

        bool IncludesGroup(SysGroup group) => group.IsActive && !group.IsDeleted &&
            (group.GroupSource == SysGroupSources.Internal && groupIds.Contains(group.Id)
                || group.GroupSource == SysGroupSources.ActiveDirectory && AuthService.MatchesExternalGroup(group, externalAccounts));

        var hasExternalGroups = externalAccounts.Count > 0;
        var groups = await db.SysGroups.AsNoTracking().Where(group => group.IsActive &&
            (groupIds.Contains(group.Id) || hasExternalGroups && group.GroupSource == SysGroupSources.ActiveDirectory)).ToArrayAsync(ct);
        var activeGroups = groups.Where(IncludesGroup).ToDictionary(group => group.Id, group => group.GroupSource);
        foreach (var entry in db.ChangeTracker.Entries<SysGroup>().Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            activeGroups.Remove(entry.Entity.Id);
            if (entry.State != EntityState.Deleted && IncludesGroup(entry.Entity)) activeGroups[entry.Entity.Id] = entry.Entity.GroupSource;
        }
        var directIds = (await db.SysUserRoles.AsNoTracking().Where(link => link.SysUserId == userId).Select(link => link.SysRoleId).ToArrayAsync(ct)).ToHashSet();
        foreach (var entry in db.ChangeTracker.Entries<SysUserRole>().Where(entry => entry.Entity.SysUserId == userId && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            directIds.Remove(entry.Entity.SysRoleId);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted) directIds.Add(entry.Entity.SysRoleId);
        }
        var activeGroupIds = activeGroups.Keys.ToArray();
        var grouped = await db.SysGroupRoles.AsNoTracking().Where(link => activeGroupIds.Contains(link.SysGroupId)).Select(link => new { link.SysGroupId, link.SysRoleId }).ToListAsync(ct);
        var groupRoles = grouped.Select(link => (link.SysGroupId, link.SysRoleId)).ToHashSet();
        foreach (var entry in db.ChangeTracker.Entries<SysGroupRole>().Where(entry => activeGroups.ContainsKey(entry.Entity.SysGroupId) && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            groupRoles.Remove((entry.Entity.SysGroupId, entry.Entity.SysRoleId));
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted) groupRoles.Add((entry.Entity.SysGroupId, entry.Entity.SysRoleId));
        }
        var localRoleIds = directIds.Concat(groupRoles.Where(link => activeGroups[link.SysGroupId] == SysGroupSources.Internal)
            .Select(link => link.SysRoleId)).ToHashSet();
        var roleIds = localRoleIds.Concat(groupRoles.Select(link => link.SysRoleId)).ToHashSet();
        var roles = await db.SysRoles.AsNoTracking().Where(role => roleIds.Contains(role.Id) && role.IsActive).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<SysRole>().Where(entry => roleIds.Contains(entry.Entity.Id) && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            roles.RemoveAll(role => role.Id == entry.Entity.Id);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted && entry.Entity.IsActive) roles.Add(entry.Entity);
        }
        // Sólo los tokens anteriores al registro de sesiones necesitan confirmar sus roles en el token.
        if (requireExternalRoleClaim && current?.SysUserPublicId == user.PublicId && !current.DirectoryAuthorizationSessionId.HasValue)
        {
            var sessionRoles = current.Roles.ToHashSet(StringComparer.OrdinalIgnoreCase);
            roles.RemoveAll(role => !localRoleIds.Contains(role.Id) && !sessionRoles.Contains(role.Code));
        }
        if (loadTaskPermissions) await LoadTaskPermissionsAsync(db, roles, ct);
        return roles;
    }

    internal static async Task LoadTaskPermissionsAsync(SataxisDbContext db, IReadOnlyCollection<SysRole> roles, CancellationToken ct)
    {
        var ids = roles.Select(role => role.Id).ToArray();
        if (ids.Length == 0) return;
        var rows = await db.SysRoleResourcePermissions.AsNoTracking().Where(grant => ids.Contains(grant.SysRoleId)
            && (grant.PermissionKey.StartsWith("ChangeTask.") || grant.PermissionKey.StartsWith("Approval.")
                || grant.PermissionKey.StartsWith("AccessOperation.") || grant.PermissionKey.StartsWith("Worker.")))
            .Select(grant => new { grant.SysRoleId, grant.PermissionKey }).ToArrayAsync(ct);
        var grants = rows.Select(grant => (grant.SysRoleId, grant.PermissionKey)).ToHashSet();
        foreach (var entry in db.ChangeTracker.Entries<SysRoleResourcePermission>().Where(entry => ids.Contains(entry.Entity.SysRoleId)
            && entry.State is EntityState.Added or EntityState.Deleted))
        {
            var pair = (entry.Entity.SysRoleId, entry.Entity.PermissionKey);
            if (entry.State == EntityState.Deleted) grants.Remove(pair);
            else if (pair.PermissionKey.StartsWith("ChangeTask.", StringComparison.Ordinal) || pair.PermissionKey.StartsWith("Approval.", StringComparison.Ordinal)
                || pair.PermissionKey.StartsWith("AccessOperation.", StringComparison.Ordinal) || pair.PermissionKey.StartsWith("Worker.", StringComparison.Ordinal))
                grants.Add(pair);
        }
        var byRole = grants.ToLookup(grant => grant.SysRoleId, grant => grant.PermissionKey);
        foreach (var role in roles) role.TaskPermissionKeys = byRole[role.Id].ToArray();
    }
    internal static bool CanView(IReadOnlyCollection<SysRole> roles, string module)
    {
        var permission = module switch
        {
            SysMenuPermissionsDocument.ChangeTasks => ChangeTaskPermissions.Read,
            "access-approval-policy" => ActionGovernancePolicyPermissions.Read,
            "access-governance-policies" => AccessGovernancePolicyPermissions.Read,
            "access-deviations" => AccessDeviationPermissions.Read,
            "persons" => PersonPermissions.Read,
            "accounts" => AccountPermissions.Read,
            "agile-roles" or "agile-role-configurations" => AgileRolePermissions.Read,
            "agile-tribes" => AgileTribePermissions.Read,
            "agile-squads" => AgileSquadPermissions.Read,
            "agile-chapters" => AgileChapterPermissions.Read,
            "agile-guilds" => AgileGuildPermissions.Read,
            "technical-roles" => TechnicalRolePermissions.Read,
            "technical-permissions" => TechnicalPermissionPermissions.Read,
            "technical-platforms" => TechnicalPlatformPermissions.Read,
            "technical-connections" => TechnicalConnectionPermissions.Read,
            "connectors" => ConnectorPermissions.Read,
            "business-applications" => BusinessApplicationPermissions.Read,
            "positions" => PositionPermissions.Read,
            "labor-roles" => LaborRolePermissions.Read,
            "cost-centers" => CostCenterPermissions.Read,
            "business-processes" => BusinessProcessPermissions.Read,
            "org-units" => OrganizationUnitPermissions.Read,
            "organization-unit-types" => OrganizationUnitTypePermissions.Read,
            "users" => SysUserPermissions.Read,
            "system-groups" => SysGroupPermissions.Read,
            "internal-roles" => SysRolePermissions.Read,
            "reports" => ReportCenterPermissions.Read,
            "report-executions" => ReportRunPermissions.Read,
            "worker-operations" => WorkerPermissions.Read,
            "certification-campaigns" => CertificationCampaignRunPermissions.Read,
            "certification-process" => CertificationCampaignPermissions.Read,
            _ => null
        };
        return permission is not null && HasTaskPermission(roles, permission);
    }

    internal static bool AllowsChangeTaskAction(IReadOnlyCollection<SysRole> roles, string action) =>
        CanView(roles, SysMenuPermissionsDocument.ChangeTasks) && HasTaskPermission(roles, action switch
        {
            "dispatch" => ChangeTaskPermissions.Dispatch,
            "retryDispatch" => ChangeTaskPermissions.RetryDispatch,
            "withdraw" => ChangeTaskPermissions.Withdraw,
            _ => string.Empty
        });

    internal static bool HasTaskPermission(IEnumerable<SysRole> roles, string key) =>
        roles.Any(role => role.TaskPermissionKeys.Contains(key, StringComparer.Ordinal));

}
