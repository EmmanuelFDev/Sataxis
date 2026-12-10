using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class NotificationProcessPresentationQuery
{
    internal static async Task<IReadOnlyDictionary<Guid, NotificationProcessPresentation>> ReadAsync(SataxisDbContext db,
        IReadOnlyCollection<NotificationOccurrence> occurrences, IReadOnlyDictionary<Guid, NotificationEventStateDto> states,
        CancellationToken ct)
    {
        var selected = occurrences.Where(NotificationProcessText.Applies).ToArray();
        if (selected.Length == 0) return new Dictionary<Guid, NotificationProcessPresentation>();
        var sourceIds = selected.Select(notice => notice.ExecutionId ?? notice.SourceId).Distinct().ToArray();
        var roots = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(item => sourceIds.Contains(item.PublicId)).ToDictionaryAsync(item => item.PublicId, ct);
        var result = new Dictionary<Guid, NotificationProcessPresentation>();
        foreach (var notice in selected)
        {
            var state = states[notice.PublicId];
            var root = roots.GetValueOrDefault(notice.ExecutionId ?? notice.SourceId);
            var metrics = NotificationResultMetricsStorage.Read(notice.ContextJson);
            var resolutions = NotificationResultMetricsStorage.ReadResolutions(notice.ContextJson);
            var resolvedOutcome = resolutions.Count > 0 && state.Code == "Completed" && state.Severity == "Success";
            if (state.Code == "Cancelled" && root is { Status: "Completed" } && !state.ChangedAt.HasValue)
            {
                var confirmed = await ReadHistoricalResolutionAsync(db, notice, root, metrics, ct);
                if (confirmed.Count > 0) { resolutions = confirmed; resolvedOutcome = true; }
            }
            string? correctedTitle = null;
            if (resolvedOutcome && !state.ChangedAt.HasValue)
            {
                state = state with { Code = "Completed", Label = "Finalizada", Severity = "Success", Description = "" };
                correctedTitle = NotificationProcessText.WithoutObsoleteCancellation(notice);
            }
            var capturedDetails = NotificationResultMetricsStorage.ReadDetails(notice.ContextJson);
            var details = capturedDetails ?? (notice.SourceType==CatalogModelNotice.SourceType && CatalogModelNotice.IsCatalog(notice)
                && metrics.Count > 0 ? null : notice.Summary);
            result[notice.PublicId] = new(NotificationProcessText.Summary(notice, root, state),
                NotificationProcessText.Details(details), state, correctedTitle, resolutions);
        }
        return result;
    }

    private static async Task<IReadOnlyList<NotificationAccessResolutionDto>> ReadHistoricalResolutionAsync(
        SataxisDbContext db, NotificationOccurrence notice, ExecutionQueueItem root,
        IReadOnlyList<NotificationMetricGroupDto> metrics, CancellationToken ct)
    {
        // Sólo fotografías con cifras completas: ninguna deducción desde comentarios o catálogos actuales.
        if (!root.FinishedAt.HasValue || root.FinishedAt > notice.OccurredAt || root.UpdatedAt > notice.OccurredAt
            || OrganizationalNoticeService.HasWarnings(root.ResultJson)) return [];
        if (metrics.Count(metric => metric.Label == "Tareas de acceso") != 1
            || metrics.Count(metric => metric.Label == "Trabajos derivados") != 1) return [];
        var access = metrics.Single(metric => metric.Label == "Tareas de acceso");
        var work = metrics.Single(metric => metric.Label == "Trabajos derivados");
        if (access is not { Cancelled: > 0, Failed: 0, Rejected: 0, Warnings: 0, Pending: 0 }
            || work is not { Failed: 0, Cancelled: 0, Rejected: 0 } || work.Completed != work.Total
            || metrics.Any(metric => metric.Label != "Tareas de acceso" && (metric.Cancelled > 0 || metric.Failed > 0 || metric.Rejected > 0))) return [];
        var scope = await OrganizationalNoticeService.ReadScopeTasksAsync(db, [root.Id], ct);
        if (scope.Warnings) return [];
        if (await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, scope.Ids).IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(item => !item.FinishedAt.HasValue || item.FinishedAt > notice.OccurredAt || item.UpdatedAt > notice.OccurredAt, ct)) return [];
        var scopeWork = scope.Metrics.SingleOrDefault();
        if (scopeWork is null || scopeWork.Total != work.Total || scopeWork.Completed != work.Completed) return [];
        var ids = await db.Set<AccessRemediationTaskOrigin>().AsNoTracking()
            .Where(origin => !origin.IsDeleted && scope.Ids.Contains(origin.ExecutionQueueItemId)
                && origin.CreatedAt <= notice.OccurredAt).Select(origin => origin.AccessRemediationTaskId).Distinct().ToArrayAsync(ct);
        var tasks = await AccessRemediationDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(task => ids.Contains(task.Id) && !task.IsDeleted).ToArrayAsync(ct);
        if (tasks.Length != access.Total || tasks.Any(task => task.UpdatedAt > notice.OccurredAt)
            || tasks.Count(task => task.Status == "Verified" && !task.IsDryRunOnly) != access.Completed) return [];
        var resolved = await ObsoleteAccessCancellationQuery.ReadAsync(db, scope.Ids, tasks, ct, notice.OccurredAt);
        return resolved.Count == access.Cancelled ? resolved.Values.ToArray() : [];
    }

    internal static UserNotificationDto Apply(UserNotificationDto notice, NotificationProcessPresentation? presentation)
        => presentation is null ? notice : notice with
        {
            Title = presentation.CorrectedTitle ?? notice.Title,
            Summary = presentation.Summary, ProcessSummary = presentation.Summary, State = presentation.State,
            Severity = presentation.Resolutions.Count > 0 && presentation.State.Severity == "Success" && !presentation.State.ChangedAt.HasValue
                ? "Success" : notice.Severity,
            Event = presentation.CorrectedTitle is not null && notice.Event is { } summary && summary.Operation == notice.Title
                ? summary with { Operation = presentation.CorrectedTitle } : notice.Event
        };
}
