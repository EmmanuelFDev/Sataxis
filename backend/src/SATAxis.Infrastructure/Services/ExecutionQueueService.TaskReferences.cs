using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<ExecutionQueueItemDto> WithTaskReferencesAsync(ExecutionQueueItemDto item, CancellationToken ct)
    {
        var roles = await new NotificationAccessPolicy(_db, _currentSysUser).RolesAsync(_currentSysUser?.SysUserId ?? 0, ct);
        if (!NotificationAccessPolicy.CanView(roles, SysMenuPermissionsDocument.ChangeTasks)) return item;
        var ids = new Guid?[] { item.PublicId, item.PredecessorExecutionQueueItemPublicId, item.WaitingForExecutionQueueItemPublicId }
            .Concat(item.BlockingChain.Select(blocker => (Guid?)blocker.Id)).OfType<Guid>().Distinct().ToArray();
        var references = await ExecutionQueueTaskReferenceQuery.ReadAsync(_db, ids, ct);
        return item with
        {
            OperationalTask = references.GetValueOrDefault(item.PublicId),
            PredecessorOperationalTask = item.PredecessorExecutionQueueItemPublicId is Guid predecessor ? references.GetValueOrDefault(predecessor) : null,
            BlockingOperationalTask = item.WaitingForExecutionQueueItemPublicId is Guid blocker ? references.GetValueOrDefault(blocker) : null,
            BlockingChain = item.BlockingChain.Select(blocker => blocker with { OperationalTask = references.GetValueOrDefault(blocker.Id) }).ToArray()
        };
    }
}
