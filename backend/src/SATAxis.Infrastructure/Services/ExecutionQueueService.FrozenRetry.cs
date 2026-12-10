using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<FrozenIdempotentReplayEvidence?> LoadFrozenRetryEvidenceAsync(ExecutionQueueItem item, CancellationToken ct)
    {
        if (!FrozenIdempotentReplayEvidence.HasLegacyMutation(item.ResultJson)) return null;
        var taskId = ResolveAccessRemediationTaskId(item);
        var task = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        if (task is null) return null;
        var type = await _db.Connectors.AsNoTracking().Where(x => x.Id == task.ConnectorId)
            .Select(x => x.TechnicalConnection.Type).SingleOrDefaultAsync(ct);
        return FrozenIdempotentReplayEvidence.Create(item, task, type);
    }
}
