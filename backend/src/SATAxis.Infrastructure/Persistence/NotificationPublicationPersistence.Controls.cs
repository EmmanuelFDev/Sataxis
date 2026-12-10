using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static partial class NotificationPublicationPersistence
{
    private static async Task PublishCatalogControlsAsync(SataxisDbContext db, IEnumerable<ExecutionQueueItem> changes,
        IReadOnlyDictionary<long, ExecutionQueueItem> ancestors, CancellationToken ct)
    {
        var emitted = new HashSet<(long RootId, Guid CommandId, bool Resume)>();
        foreach (var controlled in changes.Where(item => !item.IsDeleted))
        {
            var entry = db.Entry(controlled);
            if (entry.State != EntityState.Modified) continue;
            var previous = entry.Property(item => item.Status).OriginalValue;
            var pause = previous != ExecutionQueueStatuses.Paused && controlled.Status == ExecutionQueueStatuses.Paused && controlled.PauseRequested;
            var resume = previous == ExecutionQueueStatuses.Paused && entry.Property(item => item.PauseRequested).OriginalValue && !controlled.PauseRequested
                && controlled.Status is ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Running;
            if (!pause && !resume) continue;
            var request = await ManualControlNoticeRequest.ReadAsync(db, controlled.PublicId, resume, ct);
            if (request is null) continue; // Una espera o recuperación interna no es una orden manual.
            var lineage = new Dictionary<long, ExecutionQueueItem>();
            var current = controlled;
            while (lineage.TryAdd(current.Id, current) && current.ParentExecutionQueueItemId is { } parentId && ancestors.TryGetValue(parentId, out var parent))
                current = parent;
            var accessIds = lineage.Values.Where(item => item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue)
                .Select(item => item.EntityId!.Value).Distinct().ToArray();
            var causeIds = accessIds.Length == 0 ? [] : await db.Set<AccessRemediationTaskOrigin>().AsNoTracking()
                .Where(origin => accessIds.Contains(origin.AccessRemediationTaskId)).Select(origin => origin.ExecutionQueueItemId).Distinct().ToArrayAsync(ct);
            var causes = causeIds.Where(ancestors.ContainsKey).Select(id => ancestors[id]);
            var accountOrigins = await OrganizationalNoticeService.ReadAccountPreparationOriginsAsync(db, lineage.Values, ct);
            var scope = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, lineage.Values.Concat(causes).Concat(accountOrigins).ToArray(), ct);
            var roots = scope.Values.Where(item => !item.IsDeleted && GovernedExecutionQueueJobTypes.Contains(item.JobType))
                .Select(item => GovernedOperationSummaryQuery.OutermostGovernedTask(item, scope))
                .Concat(scope.Values.Where(item => !item.IsDeleted && (TemporalCatalogNotice.IsTask(item) || IndependentProcessNotice.IsQueue(item)
                    || item.JobType == ExecutionQueueTypes.ConnectorRead && item.EntityType == nameof(Connector) && !item.ParentExecutionQueueItemId.HasValue))).DistinctBy(item => item.Id);
            foreach (var root in roots)
            {
                if (IndependentProcessNotice.IsRunAuthorization(root) && scope.Values.Any(child => child.ParentExecutionQueueItemId == root.Id
                    && child.EntityId == root.EntityId && IndependentProcessNotice.IsAuthorizedScheduledChild(child))) continue;
                if ((CatalogControlNotice.Supports(root.EntityType) || TemporalCatalogNotice.IsTask(root) || IndependentProcessNotice.IsQueue(root)
                        || root.JobType == ExecutionQueueTypes.ConnectorRead || await FormalCatalogNotice.OwnsTaskAsync(db, root, ct))
                    && emitted.Add((root.Id, request.SourceId, resume)))
                    await CatalogControlNotice.PublishAsync(db, root, controlled, request, resume, ct);
            }
        }
    }
}
