using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal sealed record CertificationPdfRequester(long? SysUserId, Guid? SysUserPublicId, string Username, IReadOnlyList<string> Roles) : ICurrentSysUserService
{
    public string IpAddress => string.Empty;
    public string UserAgent => string.Empty;
    public string CorrelationId => string.Empty;
    public string RequestPath => string.Empty;
    public string HttpMethod => string.Empty;

    public static async Task<CertificationPdfRequester> ReadAsync(SataxisDbContext db, Guid? userId, CancellationToken ct,
        IExternalDirectoryAuthorizationReader? directory = null)
    {
        var user = await db.SysUsers.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == userId && x.IsActive, ct)
            ?? throw new UnauthorizedAccessException("El usuario que solicitó la exportación ya no está habilitado.");
        var direct = db.SysUserRoles.Where(x => x.SysUserId == user.Id).Select(x => x.SysRoleId);
        var inherited = from membership in db.SysUserGroups
            join sysGroup in db.SysGroups on membership.SysGroupId equals sysGroup.Id
            join assignment in db.SysGroupRoles on sysGroup.Id equals assignment.SysGroupId
            where membership.SysUserId == user.Id && sysGroup.IsActive
                && sysGroup.GroupSource == SysGroupSources.Internal && membership.Source == SysGroupSources.Internal
            select assignment.SysRoleId;
        var roles = await db.SysRoles.Where(x => x.IsActive && direct.Concat(inherited).Contains(x.Id)).Select(x => x.Code).Distinct().ToArrayAsync(ct);
        if (string.Equals(user.AuthenticationSource, SysAuthenticationSources.ActiveDirectory, StringComparison.OrdinalIgnoreCase)
            || string.Equals(user.UserType, SysUserTypes.ExternalAd, StringComparison.OrdinalIgnoreCase))
        {
            var identity = directory is null ? null : await directory.ReadAuthorizationAsync(user.Username, user.ExternalObjectId, user.ExternalSecurityIdentifier, ct);
            if (identity?.Succeeded != true) throw new UnauthorizedAccessException(identity?.Error ?? "No está disponible la comprobación de permisos de AD para el PDF.");
            var keys = AuthService.BuildExternalGroupKeySet(identity.Groups);
            var groups = await db.SysGroups.Where(group => group.IsActive && group.GroupSource == SysGroupSources.ActiveDirectory).ToArrayAsync(ct);
            var groupIds = groups.Where(group => AuthService.MatchesExternalGroup(group, keys)).Select(group => group.Id).ToArray();
            var externalRoles = await (from assignment in db.SysGroupRoles
                join role in db.SysRoles on assignment.SysRoleId equals role.Id
                where groupIds.Contains(assignment.SysGroupId) && role.IsActive select role.Code).ToArrayAsync(ct);
            roles = roles.Concat(externalRoles).Distinct().ToArray();
        }
        return new(user.Id, user.PublicId, user.Username, roles);
    }
}
