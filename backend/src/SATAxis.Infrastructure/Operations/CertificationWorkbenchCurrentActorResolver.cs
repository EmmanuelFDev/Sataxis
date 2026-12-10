using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCurrentActorResolver
{
    private readonly IApplicationDataSession _db;
    private readonly ICurrentSysUserService _currentSysUser;

    internal CertificationWorkbenchCurrentActorResolver(
        IApplicationDataSession db,
        ICurrentSysUserService currentSysUser
    )
    {
        _db = db;
        _currentSysUser = currentSysUser;
    }

    internal async Task<CertificationWorkbenchCampaignActor?> ResolveAsync(
        CancellationToken cancellationToken
    )
    {
        if (!_currentSysUser.SysUserPublicId.HasValue)
        {
            return null;
        }

        var sysUser = await _db.Query<SysUser>()
            .Where(x => x.PublicId == _currentSysUser.SysUserPublicId.Value && x.IsActive)
            .Select(x => new
            {
                x.PersonId
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (sysUser is null)
        {
            return null;
        }

        var person = sysUser.PersonId.HasValue
            ? await _db.Query<Person>()
                .Where(x => x.Id == sysUser.PersonId.Value)
                .Select(x => new { x.CompanyId, x.EmploymentStatus })
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        return new CertificationWorkbenchCampaignActor(
            sysUser.PersonId,
            person?.CompanyId,
            !sysUser.PersonId.HasValue || person is not null && PersonEmploymentStatuses.IsActive(person.EmploymentStatus)
        );
    }
}
