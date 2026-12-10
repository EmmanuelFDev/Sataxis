using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

internal sealed class ChangeTaskTestActor(SysUser user, string role) : ICurrentSysUserService
{
    public long? SysUserId => user.Id;
    public Guid? SysUserPublicId => user.PublicId;
    public string Username => user.Username;
    public IReadOnlyList<string> Roles => [role];
    public string IpAddress => "";
    public string UserAgent => "";
    public string CorrelationId => "";
    public string RequestPath => "";
    public string HttpMethod => "POST";
    public Guid? ModelSubmissionKey { get; init; }

    public static async Task<ChangeTaskTestActor> CreateAsync(SataxisDbContext db, bool dispatch = true, bool retryDispatch = true)
    {
        var user = new SysUser { Username = "operador-prueba-despacho", Email = "despacho@example.invalid", IsActive = true };
        var role = new SysRole
        {
            Code = "CHANGE_TASK_DISPATCH_TEST", Name = "Despacho de prueba", IsActive = true
        };
        db.AddRange(user, role);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        if (dispatch)
            db.SysRoleResourcePermissions.Add(new() { SysRoleId = role.Id, PermissionKey = AccessOperationPermissions.Dispatch });
        if (retryDispatch)
            db.SysRoleResourcePermissions.Add(new() { SysRoleId = role.Id, PermissionKey = AccessOperationPermissions.RetryDispatch });
        await SetPermissionsAsync(db, role.Id, view: true, dispatch, retryDispatch);
        return new(user, role.Code);
    }
    internal static async Task SetPermissionsAsync(SataxisDbContext db, long roleId, bool view, bool dispatch, bool retryDispatch)
    {
        var enabled = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            [ChangeTaskPermissions.Read] = view,
            [ChangeTaskPermissions.Dispatch] = dispatch,
            [ChangeTaskPermissions.RetryDispatch] = retryDispatch,
        };
        var existing = await db.SysRoleResourcePermissions
            .Where(grant => grant.SysRoleId == roleId && grant.PermissionKey.StartsWith("ChangeTask."))
            .ToDictionaryAsync(grant => grant.PermissionKey, StringComparer.Ordinal);
        foreach (var (key, allowed) in enabled)
        {
            if (existing.TryGetValue(key, out var grant))
            {
                if (!allowed) db.SysRoleResourcePermissions.Remove(grant);
            }
            else if (allowed)
                db.SysRoleResourcePermissions.Add(new() { SysRoleId = roleId, PermissionKey = key });
        }
        await db.SaveChangesAsync();
    }
}
