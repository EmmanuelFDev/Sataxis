using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class SysUserIdentityResolver(SataxisDbContext dbContext) : ISysUserIdentityResolver
{
    public async Task<SysUserSessionState?> ReadActiveSessionAsync(Guid publicId, CancellationToken cancellationToken = default)
    {
        var recoveryKey = AdministrativeRecoveryState.Key(publicId);
        var user = await dbContext.SysUsers.AsNoTracking()
            .Where(user => user.PublicId == publicId && user.IsActive && !user.IsDeleted)
            .Select(user => new { user.Id, user.PublicId, user.AuthenticationSource, user.UserType,
                Recovery = dbContext.SystemParameters.Where(parameter => parameter.Key == recoveryKey)
                    .Select(parameter => parameter.Value).FirstOrDefault() })
            .SingleOrDefaultAsync(cancellationToken);
        return user is null ? null : new SysUserSessionState(user.Id, user.PublicId, user.AuthenticationSource, user.UserType,
            AdministrativeRecoveryState.Read(user.Recovery)?.SessionRevision);
    }

    public Task<long?> ResolveActiveInternalIdAsync(
        Guid publicId,
        CancellationToken cancellationToken = default
    )
    {
        return dbContext.SysUsers
            .AsNoTracking()
            .Where(user => user.PublicId == publicId && user.IsActive)
            .Select(user => (long?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
