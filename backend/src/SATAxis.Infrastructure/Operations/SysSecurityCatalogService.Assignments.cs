using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysSecurityCatalogService
{
    private sealed record UserAssignmentsSnapshot(byte[] Version, IReadOnlyList<SysUserAssignmentState> Items);
    private sealed record GroupAssignmentsSnapshot(byte[] Version, IReadOnlyList<SysRoleGroupState> Items);
    private sealed record GroupUsersPlan(List<SysUserGroup> Remove, List<SysUserGroup> Add);
    private sealed record RoleAssignmentsPlan(List<SysUserRole> RemoveUsers, List<SysUserRole> AddUsers,
        List<SysGroupRole> RemoveGroups, List<SysGroupRole> AddGroups);

    private async Task<UserAssignmentsSnapshot> ReadGroupUsersAsync(long groupId, string groupSource, CancellationToken ct)
    {
        var users = await _data.Query<SysUser>().AsNoTracking().OrderBy(x => x.Username).ThenBy(x => x.Id).ToListAsync(ct);
        var links = await _data.Query<SysUserGroup>().AsNoTracking().Where(x => x.SysGroupId == groupId).ToListAsync(ct);
        var byUser = links.ToDictionary(x => x.SysUserId);
        var items = users.Where(x => byUser.ContainsKey(x.Id)).Select(user =>
        {
            var link = byUser[user.Id];
            return new SysUserAssignmentState(user.PublicId, user.Username, user.DisplayName, user.Email, user.IsActive,
                false, link.Source, groupSource == SysGroupSources.Internal && link.Source == SysGroupSources.Internal);
        }).ToArray();
        return new(UserReferenceVersion.Collection("SysGroupUsers", groupId, users, links), items);
    }

    private async Task<UserAssignmentsSnapshot> ReadRoleUsersAsync(long roleId, CancellationToken ct)
    {
        var users = await _data.Query<SysUser>().AsNoTracking().OrderBy(x => x.Username).ThenBy(x => x.Id).ToListAsync(ct);
        var links = await _data.Query<SysUserRole>().AsNoTracking().Where(x => x.SysRoleId == roleId).ToListAsync(ct);
        var byUser = links.ToDictionary(x => x.SysUserId);
        return new(UserReferenceVersion.Collection("SysRoleUsers", roleId, users, links),
            users.Where(x => byUser.ContainsKey(x.Id)).Select(user => new SysUserAssignmentState(user.PublicId,
                user.Username, user.DisplayName, user.Email, user.IsActive, byUser[user.Id].IsSystemAssignment,
                "Direct", !byUser[user.Id].IsSystemAssignment)).ToArray());
    }

    private async Task<GroupAssignmentsSnapshot> ReadRoleGroupsAsync(long roleId, CancellationToken ct)
    {
        var groups = await _data.Query<SysGroup>().AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(ct);
        var links = await _data.Query<SysGroupRole>().AsNoTracking().Where(x => x.SysRoleId == roleId).ToListAsync(ct);
        var byGroup = links.ToDictionary(x => x.SysGroupId);
        return new(CollectionSnapshotVersion.Create("SysRoleGroups", roleId, groups, links),
            groups.Where(x => byGroup.ContainsKey(x.Id)).Select(group => new SysRoleGroupState(group.PublicId,
                group.Code, group.Name, group.Description, group.GroupSource, group.IsActive,
                byGroup[group.Id].IsSystemAssignment)).ToArray());
    }

    private static Guid[] AssignmentIds(IReadOnlyCollection<Guid> ids, string label)
    {
        if (ids.Any(x => x == Guid.Empty) || ids.Distinct().Count() != ids.Count)
            throw new ValidationException($"La selección de {label} contiene identificadores vacíos o duplicados.");
        return ids.Order().ToArray();
    }

    private async Task<HashSet<long>> ResolveAssignmentUsersAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var selected = AssignmentIds(ids, "Usuarios");
        var users = await _data.Query<SysUser>().AsNoTracking().Where(x => selected.Contains(x.PublicId)).ToListAsync(ct);
        if (users.Count != selected.Length)
            throw new ValidationException("Uno o más Usuarios no existen o ya no están disponibles.");
        return users.Select(x => x.Id).ToHashSet();
    }

    private async Task<GroupUsersPlan> PlanGroupUsersAsync(long groupId, PutSysGroupRequest after, CancellationToken ct)
    {
        var selected = await ResolveAssignmentUsersAsync(after.SysUserIds, ct);
        // Los vínculos con sujetos eliminados conservan su historia; no pertenecen al editor vigente.
        var existing = await _data.Query<SysUserGroup>().AsNoTracking().Where(x => x.SysGroupId == groupId
            && _data.Query<SysUser>().Any(user => user.Id == x.SysUserId)).ToListAsync(ct);
        var existingIds = existing.Select(x => x.SysUserId).ToHashSet();
        if (after.GroupSource == SysGroupSources.ActiveDirectory)
        {
            if (!selected.SetEquals(existingIds))
                throw new ValidationException("Las membresías de un Grupo AD se administran en el directorio.");
            return new([], []);
        }
        if (existing.Any(x => x.Source != SysGroupSources.Internal && !selected.Contains(x.SysUserId)))
            throw new ValidationException("No se pueden retirar membresías administradas por un origen externo.");
        var remove = existing.Where(x => x.Source == SysGroupSources.Internal && !selected.Contains(x.SysUserId)).ToList();
        var add = selected.Where(x => !existingIds.Contains(x)).Select(x => new SysUserGroup
            { SysGroupId = groupId, SysUserId = x, Source = SysGroupSources.Internal }).ToList();
        foreach (var id in remove.Select(x => x.SysUserId).Concat(add.Select(x => x.SysUserId)).Distinct())
            if (await HasSecurityChangeAsync(nameof(SysUser), id, ct))
                throw new ValidationException("Un Usuario seleccionado tiene un cambio pendiente; espere su resolución.");
        return new(remove, add);
    }

    private async Task ValidateGroupAdministratorAsync(SysGroup? group, PutSysGroupRequest after,
        IReadOnlyList<SysGroupRole> removeRoles, IReadOnlyList<SysGroupRole> addRoles, CancellationToken ct)
    {
        var users = await PlanGroupUsersAsync(group?.Id ?? 0, after, ct);
        if (group is not null && ((group.IsActive && (!after.IsActive || group.GroupSource != after.GroupSource)) || removeRoles.Count > 0 || users.Remove.Count > 0)
            && !await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(_data,
            removedUserGroupIds: users.Remove.Select(x => x.Id).ToArray(),
            addedUserGroups: users.Add.Select(x => (x.SysUserId, x.SysGroupId)).ToArray(),
            removedGroupRoleIds: removeRoles.Select(x => x.Id).ToArray(),
            addedGroupRoles: addRoles.Select(x => (x.SysGroupId, x.SysRoleId)).ToArray(),
            excludedSysGroupIds: after.IsActive && after.GroupSource == SysGroupSources.Internal ? [] : [group.Id], cancellationToken: ct))
            throw new ValidationException("El cambio dejaría al sistema sin un administrador efectivo.");
    }

    private async Task PersistGroupUsersAsync(SysGroup group, PutSysGroupRequest after, OperationAuditReason auditReason, CancellationToken ct)
    {
        var plan = await PlanGroupUsersAsync(group.Id, after, ct);
        await SysRoleAssignmentSynchronizer.ApplyAsync(_data, plan.Remove, plan.Add, ct);
        var changed = plan.Remove.Select(x => x.SysUserId).Concat(plan.Add.Select(x => x.SysUserId)).Distinct().ToArray();
        var users = await _data.Query<SysUser>().Where(x => changed.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
        foreach (var link in plan.Remove)
            await WriteSecurityAuditAsync("Delete", nameof(SysUserGroup), users[link.SysUserId],
                new { SysUserPublicId = users[link.SysUserId], SysGroupPublicId = group.PublicId, link.Source },
                null, auditReason, ct);
        foreach (var link in plan.Add)
            await WriteSecurityAuditAsync("Create", nameof(SysUserGroup), users[link.SysUserId],
                null, new { SysUserPublicId = users[link.SysUserId], SysGroupPublicId = group.PublicId, link.Source },
                auditReason, ct);
    }

    private async Task<RoleAssignmentsPlan> PlanRoleAssignmentsAsync(long roleId, PutSysRoleRequest after, CancellationToken ct)
    {
        var userIds = await ResolveAssignmentUsersAsync(after.SysUserIds, ct);
        var groupIds = AssignmentIds(after.SysGroupIds, "Grupos");
        var selectedGroups = await _data.Query<SysGroup>().AsNoTracking().Where(x => groupIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(ct);
        if (selectedGroups.Count != groupIds.Length)
            throw new ValidationException("Uno o más Grupos no existen o ya no están disponibles.");
        var existingUsers = await _data.Query<SysUserRole>().AsNoTracking().Where(x => x.SysRoleId == roleId
            && _data.Query<SysUser>().Any(user => user.Id == x.SysUserId)).ToListAsync(ct);
        var existingGroups = await _data.Query<SysGroupRole>().AsNoTracking().Where(x => x.SysRoleId == roleId
            && _data.Query<SysGroup>().Any(group => group.Id == x.SysGroupId)).ToListAsync(ct);
        var users = SysRoleAssignmentSynchronizer.CreatePlan(existingUsers, userIds, x => x.SysUserId,
            x => x.IsSystemAssignment, id => new SysUserRole { SysRoleId = roleId, SysUserId = id });
        var groups = SysRoleAssignmentSynchronizer.CreatePlan(existingGroups, selectedGroups.ToHashSet(), x => x.SysGroupId,
            x => x.IsSystemAssignment, id => new SysGroupRole { SysRoleId = roleId, SysGroupId = id });
        if (users.RemovesSystemAssignment || groups.RemovesSystemAssignment)
            throw new ValidationException("Los vínculos obligatorios creados por el sistema no se pueden quitar.");
        foreach (var id in users.ChangedRoleIds)
            if (await HasSecurityChangeAsync(nameof(SysUser), id, ct))
                throw new ValidationException("Un Usuario seleccionado tiene un cambio pendiente; espere su resolución.");
        foreach (var id in groups.ChangedRoleIds)
            if (await HasSecurityChangeAsync(nameof(SysGroup), id, ct))
                throw new ValidationException("Un Grupo seleccionado tiene un cambio pendiente; espere su resolución.");
        return new(users.AssignmentsToRemove, users.AssignmentsToAdd, groups.AssignmentsToRemove, groups.AssignmentsToAdd);
    }

    private async Task ValidateRoleAssignmentsAsync(SysRole? role, PutSysRoleRequest after, CancellationToken ct)
    {
        var plan = await PlanRoleAssignmentsAsync(role?.Id ?? 0, after, ct);
        if (role is not null && (plan.RemoveUsers.Count > 0 || plan.RemoveGroups.Count > 0
                || role.IsActive && !after.IsActive || after.ResourcePermissionKeys is not null)
            && await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(_data, cancellationToken: ct)
            && !await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(_data,
            removedUserRoleIds: plan.RemoveUsers.Select(x => x.Id).ToArray(),
            addedUserRoles: plan.AddUsers.Select(x => (x.SysUserId, x.SysRoleId)).ToArray(),
            removedGroupRoleIds: plan.RemoveGroups.Select(x => x.Id).ToArray(),
            addedGroupRoles: plan.AddGroups.Select(x => (x.SysGroupId, x.SysRoleId)).ToArray(), cancellationToken: ct,
            changedRole: after.ResourcePermissionKeys is { } keys ? (role.Id, after.IsActive, keys) : null))
            throw new ValidationException("El cambio dejaría al sistema sin un administrador efectivo.");
    }

    private async Task PersistRoleAssignmentsAsync(SysRole role, PutSysRoleRequest after, OperationAuditReason auditReason, CancellationToken ct)
    {
        var plan = await PlanRoleAssignmentsAsync(role.Id, after, ct);
        await SysRoleAssignmentSynchronizer.ApplyAsync(_data, plan.RemoveUsers, plan.AddUsers, ct);
        await SysRoleAssignmentSynchronizer.ApplyAsync(_data, plan.RemoveGroups, plan.AddGroups, ct);
        var userIds = plan.RemoveUsers.Select(x => x.SysUserId).Concat(plan.AddUsers.Select(x => x.SysUserId)).Distinct().ToArray();
        var groupIds = plan.RemoveGroups.Select(x => x.SysGroupId).Concat(plan.AddGroups.Select(x => x.SysGroupId)).Distinct().ToArray();
        var users = await _data.Query<SysUser>().Where(x => userIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
        var groups = await _data.Query<SysGroup>().Where(x => groupIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
        foreach (var link in plan.RemoveUsers)
            await WriteSecurityAuditAsync("Delete", nameof(SysUserRole), users[link.SysUserId],
                new { SysUserPublicId = users[link.SysUserId], SysRolePublicId = role.PublicId, link.IsSystemAssignment },
                null, auditReason, ct);
        foreach (var link in plan.AddUsers)
            await WriteSecurityAuditAsync("Create", nameof(SysUserRole), users[link.SysUserId],
                null, new { SysUserPublicId = users[link.SysUserId], SysRolePublicId = role.PublicId, link.IsSystemAssignment },
                auditReason, ct);
        foreach (var link in plan.RemoveGroups)
            await WriteSecurityAuditAsync("Delete", nameof(SysGroupRole), groups[link.SysGroupId],
                new { SysGroupPublicId = groups[link.SysGroupId], SysRolePublicId = role.PublicId, link.IsSystemAssignment },
                null, auditReason, ct);
        foreach (var link in plan.AddGroups)
            await WriteSecurityAuditAsync("Create", nameof(SysGroupRole), groups[link.SysGroupId],
                null, new { SysGroupPublicId = groups[link.SysGroupId], SysRolePublicId = role.PublicId, link.IsSystemAssignment },
                auditReason, ct);
    }

}
