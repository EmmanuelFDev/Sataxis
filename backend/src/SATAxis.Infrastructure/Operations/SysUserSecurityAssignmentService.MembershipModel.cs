using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysUserSecurityAssignmentService
{
    private async Task ValidateUserModelAsync(SysUser? user, PutSysUserRequest after, CancellationToken ct)
    {
        foreach (var selection in new[] { after.SysGroupIds, after.SysRoleIds })
            if (selection is null || selection.Contains(Guid.Empty) || selection.Distinct().Count() != selection.Count)
                throw new ValidationException("Las selecciones de Grupos y Roles deben contener identificadores válidos, sin duplicados.");
        var selectedGroups = await ModelDb.SysGroups.Where(x => after.SysGroupIds.Contains(x.PublicId) && x.GroupSource == SysGroupSources.Internal).ToArrayAsync(ct);
        if (selectedGroups.Length != after.SysGroupIds.Count) throw new ValidationException("Sólo se pueden asignar Grupos internos efectivos; las membresías AD se obtienen del directorio.");
        var (selectedRoles, error) = await SysRoleAssignmentSynchronizer.ResolveSelectedRoleIdsAsync(_data, after.SysRoleIds, ct);
        if (error is not null) throw new ValidationException(error);
        var userId = user?.Id ?? 0;
        var roles = await ModelDb.SysUserRoles.AsNoTracking().Where(x => x.SysUserId == userId && ModelDb.SysRoles.Any(r => r.Id == x.SysRoleId)).ToArrayAsync(ct);
        var groups = await ModelDb.SysUserGroups.AsNoTracking().Where(x => x.SysUserId == userId && x.Source == SysGroupSources.Internal
            && ModelDb.SysGroups.Any(g => g.Id == x.SysGroupId)).ToArrayAsync(ct);
        var removedRoles = roles.Where(x => !selectedRoles.Contains(x.SysRoleId)).ToArray();
        if (removedRoles.Any(x => x.IsSystemAssignment)) throw new ValidationException("La asignación obligatoria del administrador bootstrap no se puede quitar.");
        if (user is not null && after.Username != user.Username && await ModelDb.SysUserRoles.AnyAsync(x => x.SysUserId == user.Id && x.IsSystemAssignment, ct))
            throw new ValidationException("El usuario de ingreso del administrador bootstrap no se puede modificar.");
        var selectedGroupIds = selectedGroups.Select(x => x.Id).ToHashSet();
        var removedGroups = groups.Where(x => !selectedGroupIds.Contains(x.SysGroupId)).ToArray();
        var addedGroups = selectedGroupIds.Except(groups.Select(x => x.SysGroupId)).Select(id => (userId, id)).ToArray();
        var addedRoles = selectedRoles.Except(roles.Select(x => x.SysRoleId)).Select(id => (userId, id)).ToArray();
        foreach (var group in selectedGroups.Where(x => !groups.Any(g => g.SysGroupId == x.Id)))
            if (await GovernedCatalogCommand.PendingAsync(ModelDb, nameof(SysGroup), group.Id, ct))
                throw new ValidationException("Un Grupo seleccionado tiene un cambio pendiente.");
        foreach (var roleId in selectedRoles.Except(roles.Select(x => x.SysRoleId)))
            if (await GovernedCatalogCommand.PendingAsync(ModelDb, nameof(SysRole), roleId, ct))
                throw new ValidationException("Un Rol seleccionado tiene un cambio pendiente.");
        foreach (var groupId in removedGroups.Select(x => x.SysGroupId).Distinct())
            if (await GovernedCatalogCommand.PendingAsync(ModelDb, nameof(SysGroup), groupId, ct))
                throw new ValidationException("Un Grupo que se intenta retirar tiene un cambio pendiente.");
        foreach (var roleId in removedRoles.Select(x => x.SysRoleId).Distinct())
            if (await GovernedCatalogCommand.PendingAsync(ModelDb, nameof(SysRole), roleId, ct))
                throw new ValidationException("Un Rol que se intenta retirar tiene un cambio pendiente.");
        if (user is not null && ((user.IsActive && !after.IsActive) || removedRoles.Length > 0 || removedGroups.Length > 0)
            && !await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(_data,
                excludedSysUserIds: after.IsActive ? [] : [user.Id], removedUserRoleIds: removedRoles.Select(x => x.Id).ToArray(),
                removedUserGroupIds: removedGroups.Select(x => x.Id).ToArray(), addedUserRoles: addedRoles, addedUserGroups: addedGroups, cancellationToken: ct))
            throw new ValidationException("El cambio dejaría al sistema sin un administrador efectivo.");
    }

    private async Task<string> UserDependenciesAsync(long userId, PutSysUserRequest after, string? protectedCredentials, CancellationToken ct)
    {
        var memberships = await ModelDb.SysUserGroups.AsNoTracking().Where(x => x.SysUserId == userId && x.Source == SysGroupSources.Internal)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.SysGroupId, x.Source, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var assignments = await ModelDb.SysUserRoles.AsNoTracking().Where(x => x.SysUserId == userId).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.SysRoleId, x.IsSystemAssignment, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var groupIds = memberships.Select(x => x.SysGroupId).ToArray(); var roleIds = assignments.Select(x => x.SysRoleId).ToArray();
        var groups = await ModelDb.SysGroups.IgnoreQueryFilters().AsNoTracking().Where(x => groupIds.Contains(x.Id) || after.SysGroupIds.Contains(x.PublicId)).OrderBy(x => x.Id)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArrayAsync(ct);
        var roles = await ModelDb.SysRoles.IgnoreQueryFilters().AsNoTracking().Where(x => roleIds.Contains(x.Id) || after.SysRoleIds.Contains(x.PublicId)).OrderBy(x => x.Id)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArrayAsync(ct);
        var people = await ModelDb.Persons.IgnoreQueryFilters().AsNoTracking().Where(x => x.PublicId == after.PersonId)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted }).ToArrayAsync(ct);
        return JsonSerializer.Serialize(new { Memberships = memberships, Assignments = assignments, Groups = groups, Roles = roles, People = people,
            ProtectedCredentialsHash = protectedCredentials is null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(protectedCredentials))) }, GovernedCatalogCommand.Json);
    }

    public async Task<OperationResult<SysUserGroupsResponse>> SyncSysGroupsAsync(Guid sysUserId, IReadOnlyCollection<Guid> sysGroupIds,
        byte[] collectionVersion, CancellationToken cancellationToken = default, string? operationReason = null)
    {
        var current = await GetSysUserAsync(sysUserId, cancellationToken);
        if (current is null) return OperationResult<SysUserGroupsResponse>.NotFound();
        var request = CopyUserPut(PutSysUserRequest.From(current), current.RowVersion, sysGroupIds, current.SysRoleIds,
            collectionVersion, current.SysRoleCollectionVersion, operationReason: operationReason);
        var result = await SubmitUserModelAsync(sysUserId, request.ToSaveRequest(current.UserType), request, false, cancellationToken);
        if (result.Status == OperationStatus.Conflict) return OperationResult<SysUserGroupsResponse>.Conflict(result.Error!);
        if (result.Status != OperationStatus.Success) return OperationResult<SysUserGroupsResponse>.Validation(result.Error!);
        var snapshot = (await GetSysGroupsAsync(sysUserId, cancellationToken)).Value!;
        return OperationResult<SysUserGroupsResponse>.Success(snapshot with { GovernedTask = result.Value!.GovernedTask });
    }

    public async Task<OperationResult<SysUserRolesResponse>> SyncSysRolesAsync(Guid sysUserId, IReadOnlyCollection<Guid> sysRoleIds,
        byte[] collectionVersion, CancellationToken cancellationToken = default, string? operationReason = null)
    {
        var current = await GetSysUserAsync(sysUserId, cancellationToken);
        if (current is null) return OperationResult<SysUserRolesResponse>.NotFound();
        var request = CopyUserPut(PutSysUserRequest.From(current), current.RowVersion, current.SysGroupIds, sysRoleIds,
            current.SysGroupCollectionVersion, collectionVersion, operationReason: operationReason);
        var result = await SubmitUserModelAsync(sysUserId, request.ToSaveRequest(current.UserType), request, false, cancellationToken);
        if (result.Status == OperationStatus.Conflict) return OperationResult<SysUserRolesResponse>.Conflict(result.Error!);
        if (result.Status != OperationStatus.Success) return OperationResult<SysUserRolesResponse>.Validation(result.Error!);
        var snapshot = (await GetSysRolesAsync(sysUserId, cancellationToken)).Value!;
        return OperationResult<SysUserRolesResponse>.Success(snapshot with { GovernedTask = result.Value!.GovernedTask });
    }
}
