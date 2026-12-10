using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class UserNotificationCenterService
{
    public async Task<IReadOnlyList<OperationNotificationDto>> OperationResultsAsync(
        OperationNotificationRequest request, CancellationToken ct)
    {
        if (request.TaskIds.Length is 0 or > 500)
            throw new ArgumentException("Se debe indicar entre 1 y 500 tareas para consultar sus resultados.");
        var userId = await UserIdAsync(ct);
        var taskIds = request.TaskIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        var local = await LocalOperationResultsAsync(taskIds, request.ReceivedAfter, userId, ct);
        var organizational = local.Concat(await OrganizationalOperationResultsAsync(taskIds, request.ReceivedAfter, userId, ct)).ToArray();
        var jobs = GovernedExecutionQueueJobTypes.All.ToArray();
        var requested = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(task => !task.IsDeleted && taskIds.Contains(task.PublicId)
                && task.RequestedBySysUserId == userId && jobs.Contains(task.JobType))
            .Select(task => task.Id).ToArrayAsync(ct);
        var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, requested, false, ct);
        if (snapshots.Count == 0) return organizational;
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, snapshots.Select(row => row.Task).ToArray(), ct);
        var rootIds = snapshots.Select(row => GovernedOperationSummaryQuery.OutermostGovernedTask(row.Task, ancestors).Id).Distinct().ToArray();
        var roots = (await GovernedOperationSummaryQuery.ForTasksAsync(db, rootIds, false, ct))
            .ToDictionary(row => row.Task.PublicId);
        var sourceIds = roots.Keys.ToArray();
        if (sourceIds.Length == 0) return organizational;

        // Copias personales autorizadas; la consulta no crea avisos ni cambia lectura/archivo.
        // No depende de los 25 avisos recientes ni de la página actual de la bandeja.
        var query = await AuthorizedAsync(userId, ct);
        var rows = await query.AsNoTracking().Where(row => sourceIds.Contains(row.Occurrence.SourceId)
                && (row.Occurrence.SourceType == "Model" || row.Occurrence.SourceType == "Execution"
                    || row.Occurrence.SourceType == CatalogModelNotice.SourceType)
                && (row.Occurrence.Kind == "ProcessResult"
                    || row.Occurrence.Kind == "ApprovalResolved" && row.Occurrence.Severity == "Warning")
                && row.CreatedAt > request.ReceivedAfter)
            .OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id).ToListAsync(ct);
        var latest = rows.Where(row => CatalogModelNotice.IsCatalog(row.Occurrence)
                || GovernedResultNoticeIdentity.IsCompletedOperation(row.Occurrence, roots[row.Occurrence.SourceId].Task)
                || !roots[row.Occurrence.SourceId].NotificationPending)
            .DistinctBy(row => row.Occurrence.SourceId).ToArray();
        var notifications = await MapEventsAsync(latest, userId, null, ct);
        var bySource = latest.Select((row, index) => (row.Occurrence.SourceId, Notification: notifications[index],
                Outcome: row.Occurrence.SourceType == CatalogModelNotice.SourceType && row.Occurrence.EventKey == CatalogModelNotice.Key(row.Occurrence.SourceId)
                    || GovernedResultNoticeIdentity.IsCompletedOperation(row.Occurrence, roots[row.Occurrence.SourceId].Task)
                    ? ExecutionQueueStatuses.Completed
                    : row.Occurrence.Severity == "Error" ? ExecutionQueueStatuses.Failed
                    : row.Occurrence.EventKey.Contains(":Rejected", StringComparison.Ordinal) ? ExecutionQueueStatuses.Rejected
                    : row.Occurrence.EventKey.Contains(":Cancelled", StringComparison.Ordinal) ? ExecutionQueueStatuses.Cancelled
                    : roots[row.Occurrence.SourceId].NotificationOutcome))
            .ToDictionary(row => row.SourceId);
        return organizational.Concat(snapshots.Where(row => bySource.ContainsKey(GovernedOperationSummaryQuery.OutermostGovernedTask(row.Task, ancestors).PublicId))
            .Select(row => new OperationNotificationDto(row.Task.PublicId,
                bySource[GovernedOperationSummaryQuery.OutermostGovernedTask(row.Task, ancestors).PublicId].Outcome,
                roots[GovernedOperationSummaryQuery.OutermostGovernedTask(row.Task, ancestors).PublicId].Summary.Applied,
                bySource[GovernedOperationSummaryQuery.OutermostGovernedTask(row.Task, ancestors).PublicId].Notification))).ToArray();
    }

    private async Task<IReadOnlyList<OperationNotificationDto>> LocalOperationResultsAsync(Guid[] ids,
        DateTimeOffset after, long userId, CancellationToken ct)
    {
        var states = await db.ModelChangeRequests.AsNoTracking()
            .Where(x => ids.Contains(x.PublicId) && x.RequestedBySysUserId == userId && !x.ExecutionQueueItemId.HasValue)
            .ToDictionaryAsync(x => x.PublicId, x => x.Status, ct);
        if (states.Count == 0) return [];
        var keys = states.Keys.ToArray();
        var authorized = await AuthorizedAsync(userId, ct);
        var copies = await authorized.AsNoTracking().Where(x => keys.Contains(x.Occurrence.SourceId) && x.CreatedAt > after
            && (x.Occurrence.Kind == "ProcessResult" || x.Occurrence.Kind == "ApprovalResolved"))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync(ct);
        var final = copies.Where(x => states[x.Occurrence.SourceId] switch
        {
            ModelChangeRequestStatuses.Applied => CatalogModelNotice.IsCatalog(x.Occurrence)
                && x.Occurrence.EventKey == CatalogModelNotice.Key(x.Occurrence.SourceId),
            ModelChangeRequestStatuses.Failed => CatalogRequestAttentionNotice.IsFinal(x.Occurrence),
            ModelChangeRequestStatuses.Rejected => x.Occurrence.SourceType == ModelChangeApprovalGate.RequestSource
                && x.Occurrence.Kind == "ApprovalResolved" && x.Occurrence.Severity == "Warning",
            _ => false
        }).DistinctBy(x => x.Occurrence.SourceId).ToArray();
        var mapped = await MapEventsAsync(final, userId, null, ct);
        return final.Select((copy, index) =>
        {
            var id = copy.Occurrence.SourceId;
            var applied = states[id] == ModelChangeRequestStatuses.Applied;
            return new OperationNotificationDto(id, applied ? ExecutionQueueStatuses.Completed
                : states[id] == ModelChangeRequestStatuses.Rejected ? ExecutionQueueStatuses.Rejected
                : ExecutionQueueStatuses.Failed, applied, mapped[index]);
        }).ToArray();
    }

    private async Task<IReadOnlyList<OperationNotificationDto>> OrganizationalOperationResultsAsync(Guid[] requestedIds,
        DateTimeOffset after, long userId, CancellationToken ct)
    {
        var roots = await db.ExecutionQueueItems.AsNoTracking().Where(task => requestedIds.Contains(task.PublicId)
            && task.RequestedBySysUserId == userId).ToDictionaryAsync(task => task.Id, ct);
        var rootIds = roots.Keys.ToArray();
        var stages = await db.ExecutionQueueItems.AsNoTracking().Where(task => !task.IsDeleted
            && (rootIds.Contains(task.Id) || task.ParentExecutionQueueItemId.HasValue && rootIds.Contains(task.ParentExecutionQueueItemId.Value))
            && (task.PayloadJson.Contains("\"organizationalNotice\"")
                || task.PayloadJson.Contains("\"organizationalNoticeProposal\""))).ToListAsync(ct);
        var contexts = stages.Select(task => (Task: task, Context: OrganizationalNoticeMetadata.Read(task) ?? OrganizationalNoticeMetadata.ReadProposal(task)))
            .Where(row => row.Context is not null).ToDictionary(row => row.Task.PublicId);
        var stageIds = contexts.Keys.ToArray();
        var authorized = await AuthorizedAsync(userId, ct);
        var notices = await authorized.AsNoTracking().Where(row => stageIds.Contains(row.Occurrence.SourceId)
            && row.Occurrence.Kind == OrganizationalNoticeContext.Kind && row.Occurrence.SourceType == OrganizationalNoticeContext.SourceType
            && (row.Occurrence.EventKey.Contains(":result:") || row.Occurrence.EventKey.Contains(":unapplied:")
                || row.Occurrence.EventKey.Contains(":applied:")) && row.CreatedAt > after)
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).ToListAsync(ct);
        var mapped = await MapEventsAsync(notices, userId, null, ct);
        return notices.Select((row, index) => new OperationNotificationDto(
            contexts[row.Occurrence.SourceId].Context!.RequestId ?? row.Occurrence.SourceId,
            row.Occurrence.EventKey.Contains(":result:") ? OrganizationalNoticeMetadata.ResultOutcome(row.Occurrence)
                : row.Occurrence.EventKey.Contains(":unapplied:") ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed,
            !row.Occurrence.EventKey.Contains(":unapplied:"), mapped[index])).ToArray();
    }
}
