using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed record GovernedOperationPermissions(bool ExecuteAccess, bool VerifyAccess, bool RequestException,
    bool DispatchAccess, bool RetryAccessDispatch)
{
    internal IReadOnlySet<string> WorkerKeys { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    internal bool CanReadChangeTasks { get; init; }
    internal bool CanQueueAccess(string status, bool manualDispatch) =>
        status == AccessRemediationStatuses.Failed || !manualDispatch
            ? RetryAccessDispatch : DispatchAccess;

    internal static GovernedOperationPermissions FromKeys(IEnumerable<string> keys)
    {
        var grants = keys.ToHashSet(StringComparer.Ordinal);
        var canConsult = grants.Contains(ChangeTaskPermissions.Read);
        return new(grants.Contains(AccessOperationPermissions.Execute), grants.Contains(AccessOperationPermissions.Verify),
            grants.Contains(AccessOperationPermissions.RequestException),
            canConsult && grants.Contains(AccessOperationPermissions.Dispatch),
            canConsult && grants.Contains(AccessOperationPermissions.RetryDispatch))
        {
            CanReadChangeTasks = canConsult,
            WorkerKeys = grants.Where(key => key.StartsWith("Worker.", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal)
        };
    }

    internal static async Task<GovernedOperationPermissions> LoadAsync(SataxisDbContext db, ICurrentSysUserService? current, CancellationToken ct)
    {
        if (current is null) return FromKeys([]);
        var id = await db.SysUsers.AsNoTracking().Where(x => x.IsActive && !x.IsDeleted
            && (current.SysUserPublicId.HasValue ? x.PublicId == current.SysUserPublicId.Value : x.Id == current.SysUserId))
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        if (!id.HasValue) return FromKeys([]);
        var roles = await new NotificationAccessPolicy(db, current).RolesAsync(id.Value, ct);
        return FromKeys(roles.SelectMany(role => role.TaskPermissionKeys));
    }
}
