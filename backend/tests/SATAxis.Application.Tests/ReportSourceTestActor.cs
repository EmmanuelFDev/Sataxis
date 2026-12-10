using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

internal static class ReportSourceTestActor
{
    internal static async Task<CertificationPdfRequester> CreateAsync(SataxisDbContext db, params string[] reportCodes)
    {
        var key = Guid.NewGuid().ToString("N");
        var user = new SysUser { Username = $"lector-{key}", Email = $"{key}@example.test", IsActive = true };
        var role = new SysRole { Code = $"LECTOR_{key}", Name = "Lector de reportes", IsActive = true };
        db.AddRange(user, role);
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        db.AddRange(reportCodes.SelectMany(code => ReportSourcePermissions.RequireFor(code, export: true))
            .Distinct(StringComparer.Ordinal)
            .Select(permission => new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = permission }));
        await db.SaveChangesAsync();
        return new CertificationPdfRequester(user.Id, user.PublicId, user.Username, [role.Code]);
    }
}
