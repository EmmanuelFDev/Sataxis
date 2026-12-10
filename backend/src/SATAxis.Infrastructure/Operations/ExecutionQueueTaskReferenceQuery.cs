using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Relaciona trabajos con tareas persistidas; no reconstruye relaciones por correlación o entidad compartida.</summary>
internal static class ExecutionQueueTaskReferenceQuery
{
    internal static async Task<IReadOnlyDictionary<Guid, ExecutionQueueTaskReferenceDto>> ReadAsync(
        SataxisDbContext db, IReadOnlyCollection<Guid> jobIds, CancellationToken ct)
    {
        var jobs = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(job => !job.IsDeleted && jobIds.Contains(job.PublicId)).ToArrayAsync(ct);
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, jobs, ct);
        var candidates = ancestors.Values.Where(job => !job.IsDeleted).ToArray();
        var candidateIds = candidates.Select(job => job.Id).ToArray();
        var candidatePublicIds = candidates.Select(job => job.PublicId).ToArray();
        var proposals = (await db.AccessChangeEntitySnapshots.AsNoTracking().IgnoreQueryFilters()
            .Where(snapshot => !snapshot.IsDeleted && candidateIds.Contains(snapshot.ExecutionQueueItemId))
            .Select(snapshot => snapshot.ExecutionQueueItemId).ToArrayAsync(ct)).ToHashSet();
        var workflowSources = (await db.ApprovalWorkflows.AsNoTracking().IgnoreQueryFilters()
            .Where(workflow => !workflow.IsDeleted && workflow.SourceType == "Model" && candidatePublicIds.Contains(workflow.SourceId))
            .Select(workflow => workflow.SourceId).ToArrayAsync(ct)).ToHashSet();
        var accessIds = candidates.Where(IsAccessJob).ToDictionary(job => job.Id,
            job => AccessRemediationQueueReference.ResolveTaskId(job.EntityType, job.EntityId, job.PayloadJson));
        var taskIds = accessIds.Values.Where(id => id > 0).Distinct().ToArray();
        var accessTasks = await db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(task => !task.IsDeleted && taskIds.Contains(task.Id)).ToDictionaryAsync(task => task.Id, task => task.PublicId, ct);
        var result = new Dictionary<Guid, ExecutionQueueTaskReferenceDto>();
        foreach (var job in jobs)
        {
            var current = job;
            var visited = new HashSet<long>();
            while (!current.IsDeleted && visited.Add(current.Id))
            {
                if (GovernedExecutionQueueJobTypes.Contains(current.JobType)
                    && (current.RequestSource == "SATAxis.AccessChange" || proposals.Contains(current.Id) || workflowSources.Contains(current.PublicId)))
                {
                    result[job.PublicId] = new(current.PublicId, ExecutionQueueTaskKind.ModelChange, current.Id != job.Id);
                    break;
                }
                if (accessIds.TryGetValue(current.Id, out var taskId) && accessTasks.TryGetValue(taskId, out var taskPublicId))
                {
                    result[job.PublicId] = new(taskPublicId, ExecutionQueueTaskKind.AccessRemediation, current.Id != job.Id);
                    break;
                }
                if (current.ParentExecutionQueueItemId is not long parentId || !ancestors.TryGetValue(parentId, out var parent)) break;
                current = parent;
            }
        }
        return result;
    }

    private static bool IsAccessJob(ExecutionQueueItem item) => ExecutionQueueOperationLabels.UsesAccessTask(item.JobType)
        || item.JobType == ExecutionQueueTypes.AccessRemediationObservation;
}
