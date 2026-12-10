using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessIdentityCorrectionHistory
{
    // Falta/ambigüedad de receptor lógico no acredita identidad ni acceso físico.
    // La certificación y los otros tipos conservan su protección, incluso retirados.
    internal static IQueryable<AccessDeviation> IdentityBlockingDeviations(SataxisDbContext db)
        => db.AccessDeviations.IgnoreQueryFilters().AsNoTracking().Where(x =>
            x.DeviationType != AccessDeviationTypes.MissingRecipientAccount
                && x.DeviationType != AccessDeviationTypes.AmbiguousRecipientAccount
            || x.CertificationCampaignId.HasValue || x.CertificationItemId.HasValue);

    internal static async Task<HashSet<long>> BlockingTasksAsync(SataxisDbContext db,
        IReadOnlyCollection<AccessRemediationTask> tasks, CancellationToken ct)
    {
        var taskIds = tasks.Select(x => x.Id).ToArray();
        if (taskIds.Length == 0) return [];
        var runs = await db.AutomatedRemediationRuns.AsNoTracking()
            .Where(x => taskIds.Contains(x.AccessRemediationTaskId)).ToArrayAsync(ct);
        var jobs = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue && taskIds.Contains(x.EntityId.Value))
            .Select(x => new { x.Id, TaskId = x.EntityId!.Value, x.Status, x.Attempts, x.ResultJson }).ToArrayAsync(ct);
        var blocked = new HashSet<long>();
        var jobIds = jobs.Select(x => x.Id).ToArray();
        var writes = await db.PlatformAccessChangeEvidence.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Operation != TechnicalPermissionOperationTypes.Query
                && (x.AccessRemediationTaskId.HasValue && taskIds.Contains(x.AccessRemediationTaskId.Value)
                    || x.ExecutionQueueItemId.HasValue && jobIds.Contains(x.ExecutionQueueItemId.Value)))
            .Select(x => new { x.AccessRemediationTaskId, x.ExecutionQueueItemId }).ToArrayAsync(ct);
        blocked.UnionWith(writes.Where(x => x.AccessRemediationTaskId.HasValue).Select(x => x.AccessRemediationTaskId!.Value));
        var writeJobIds = writes.Where(x => x.ExecutionQueueItemId.HasValue).Select(x => x.ExecutionQueueItemId!.Value).ToHashSet();
        blocked.UnionWith(jobs.Where(job => writeJobIds.Contains(job.Id)).Select(x => x.TaskId));
        var runsByTask = runs.ToLookup(x => x.AccessRemediationTaskId);
        var jobsByTask = jobs.ToLookup(x => x.TaskId);
        foreach (var task in tasks)
        {
            var attempts = runsByTask[task.Id].ToArray();
            var queue = jobsByTask[task.Id].ToArray();
            var neverStarted = task.Status is AccessRemediationStatuses.Cancelled or AccessRemediationStatuses.Rejected
                && attempts.Length == 0 && queue.All(x => x.Attempts == 0
                    && x.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected or ExecutionQueueStatuses.Failed)
                && !task.ExecutedAt.HasValue && !task.VerifiedAt.HasValue;
            if (task.VerifiedAt.HasValue || task.Status is not (AccessRemediationStatuses.Failed or AccessRemediationStatuses.Cancelled
                    or AccessRemediationStatuses.Closed or AccessRemediationStatuses.Rejected)
                || queue.Any(x => x.Status is ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Running
                    or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused or ExecutionQueueStatuses.Scheduled
                    || AccessRemediationExecutionPolicy.HasPossibleExternalMutation(0, x.ResultJson))
                || !neverStarted && (!NeverMutated(task.ResultSummary)
                    || attempts.Any(x => x.Status != "Failed" || !NeverMutated(x.ResultJson))))
                blocked.Add(task.Id);
        }
        return blocked;
    }

    private static bool NeverMutated(string json)
        => AccessRemediationExecutionPolicy.ReadRetryEvidence(json, out _) is
            { Version: 1, ExternalMutationStarted: false, ExternalEffectPossible: false };
}
