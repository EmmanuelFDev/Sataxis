using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed class ChangeTaskAuthorization(SataxisDbContext db, ICurrentSysUserService current) : IChangeTaskAuthorization
{
    private Task<long?> UserIdAsync(CancellationToken ct) => db.SysUsers.AsNoTracking()
        .Where(user => user.PublicId == current.SysUserPublicId && user.IsActive)
        .Select(user => (long?)user.Id).SingleOrDefaultAsync(ct);

    public async Task<bool> CanDecideAsync(string sourceType, Guid taskId, CancellationToken cancellationToken)
    {
        if (await UserIdAsync(cancellationToken) is not long userId) return false;
        if (sourceType == "Model" && await db.ModelChangeRequests.AnyAsync(x => x.PublicId == taskId, cancellationToken))
            sourceType = ModelChangeApprovalGate.RequestSource;
        return await new ApprovalWorkflowService(db, current).CanDecideAsync(sourceType, taskId, userId, cancellationToken);
    }

    public async Task<bool> CanOperateAsync(ChangeTaskAction action, CancellationToken cancellationToken) =>
        CanOperate(await CurrentRolesAsync(cancellationToken), action);

    public async Task<bool> CanDecideModelAsync(CancellationToken cancellationToken) =>
        await UserIdAsync(cancellationToken) is not null;

    private async Task<IReadOnlyCollection<SysRole>> CurrentRolesAsync(CancellationToken ct) =>
        await UserIdAsync(ct) is long userId ? await new NotificationAccessPolicy(db, current).RolesAsync(userId, ct) : [];

    internal static bool CanOperate(IReadOnlyCollection<SysRole> roles, ChangeTaskAction action) =>
        NotificationAccessPolicy.AllowsChangeTaskAction(roles, action switch
        {
            ChangeTaskAction.Dispatch => "dispatch",
            ChangeTaskAction.RetryDispatch => "retryDispatch",
            ChangeTaskAction.Withdraw => "withdraw",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        });
}
