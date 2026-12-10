using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed record ExecutionQueueDescendantRow(
    long Id,
    long ParentId,
    Guid PublicId,
    string Status,
    int Depth,
    bool IsDetachedRetry = false,
    long? AccessTaskId = null);

internal static class ExecutionQueueDescendantQuery
{
    public static async Task<IReadOnlyDictionary<long, IReadOnlyList<ExecutionQueueDescendantRow>>> LoadAsync(
        SataxisDbContext db,
        IEnumerable<long> rootIds,
        CancellationToken cancellationToken, bool includeDetachedRetries = true)
    {
        var roots = rootIds.Distinct().ToArray();
        var mutableByRoot = roots.ToDictionary(rootId => rootId, _ => new List<ExecutionQueueDescendantRow>());
        if (roots.Length == 0)
            return new Dictionary<long, IReadOnlyList<ExecutionQueueDescendantRow>>();

        var frontier = roots.Select(rootId => (RootId: rootId, ItemId: rootId, Depth: 0)).ToArray();
        while (frontier.Length > 0)
        {
            var parentIds = frontier.Select(item => item.ItemId).Distinct().ToArray();
            var parentMetadata = frontier.ToDictionary(item => item.ItemId, item => (item.RootId, item.Depth));
            var children = await ExecutionQueueDependencyQuery.ReadCommittedForParents(db, parentIds).AsNoTracking().IgnoreQueryFilters()
                .Where(item => !item.IsDeleted)
                .OrderBy(item => item.Id)
                .Select(item => new
                {
                    item.Id,
                    ParentId = item.ParentExecutionQueueItemId!.Value,
                    item.PublicId,
                    item.Status,
                    AccessTaskId = item.EntityType == nameof(AccessRemediationTask) ? item.EntityId : null
                })
                .ToListAsync(cancellationToken);

            var next = new List<(long RootId, long ItemId, int Depth)>();
            foreach (var child in children)
            {
                var parent = parentMetadata[child.ParentId];
                var depth = parent.Depth + 1;
                mutableByRoot[parent.RootId].Add(new(
                    child.Id,
                    child.ParentId,
                    child.PublicId,
                    child.Status,
                    depth,
                    AccessTaskId: child.AccessTaskId));
                next.Add((parent.RootId, child.Id, depth));
            }

            frontier = next.ToArray();
        }

        if (includeDetachedRetries)
        {
            var scopes = roots.ToDictionary(root => root, root => mutableByRoot[root].Select(row => row.Id).Append(root).ToHashSet());
            while (true)
            {
                var knownIds = scopes.Values.SelectMany(scope => scope).Distinct().ToArray();
                var retries = (await ExecutionQueueFollowUpScopeQuery.DetachedRetriesAsync(db, knownIds, cancellationToken, includeKnownRetries: true))
                    .Where(retry => scopes.Values.Any(scope => scope.Contains(retry.OriginId) && !scope.Contains(retry.Item.Id))).ToArray();
                if (retries.Length == 0) break;
                var nested = await LoadAsync(db, retries.Select(row => row.Item.Id), cancellationToken, includeDetachedRetries: false);
                foreach (var root in roots)
                {
                    var scope = scopes[root];
                    foreach (var retry in retries.Where(retry => scope.Contains(retry.OriginId) && !scope.Contains(retry.Item.Id)))
                    {
                        var depth = retry.OriginId == root ? 1 : mutableByRoot[root].Single(row => row.Id == retry.OriginId).Depth + 1;
                        scope.Add(retry.Item.Id);
                        mutableByRoot[root].Add(new(retry.Item.Id, retry.OriginId, retry.Item.PublicId, retry.Item.Status, depth, true,
                            retry.Item.EntityType == nameof(AccessRemediationTask) ? retry.Item.EntityId : null));
                        foreach (var child in nested[retry.Item.Id])
                            if (scope.Add(child.Id)) mutableByRoot[root].Add(child with { Depth = child.Depth + depth });
                    }
                }
            }
        }

        return mutableByRoot.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<ExecutionQueueDescendantRow>)pair.Value);
    }

    public static async Task<Dictionary<long, ExecutionQueueChildSummaryDto?>> SummariesAsync(
        SataxisDbContext db, IReadOnlyDictionary<long, IReadOnlyList<ExecutionQueueDescendantRow>> descendants,
        CancellationToken cancellationToken)
    {
        var closed = await LoadClosedFailuresAsync(db, descendants, cancellationToken);
        return descendants.ToDictionary(pair => pair.Key,
            pair => Summary(pair.Value, HistoricalFailureIds(pair.Key, pair.Value, closed)));
    }

    public static async Task<HashSet<long>> LoadClosedFailuresAsync(
        SataxisDbContext db, IReadOnlyDictionary<long, IReadOnlyList<ExecutionQueueDescendantRow>> descendants,
        CancellationToken cancellationToken)
    {
        var candidates = descendants
            .Where(pair => pair.Value.Any(row => row.Status == ExecutionQueueStatuses.Failed))
            .SelectMany(pair => pair.Value.Where(row => row.Status == ExecutionQueueStatuses.Failed)
                .Select(row => row.Id).Append(pair.Key))
            .Distinct()
            .ToArray();
        if (candidates.Length == 0) return [];

        var recordedIds = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(item => candidates.Contains(item.Id) && !item.IsDeleted
                && item.ResultJson.Contains(AdministrativeClosureMetadata.PropertyName))
            .Select(item => item.Id)
            .ToArrayAsync(cancellationToken);
        var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(
            db, recordedIds, false, cancellationToken, summaryOnly: true);
        return snapshots.Where(snapshot => snapshot.Summary.AdministrativeClosure is not null)
            .Select(snapshot => snapshot.Task.Id).ToHashSet();
    }

    public static HashSet<long> HistoricalFailureIds(long rootId, IReadOnlyCollection<ExecutionQueueDescendantRow> rows,
        IReadOnlySet<long> closed)
    {
        var rootClosed = closed.Contains(rootId);
        var superseded = rows.Where(row => row.IsDetachedRetry).Select(row => row.ParentId).ToHashSet();
        var latestAccessAttempt = rows.Where(row => row.AccessTaskId.HasValue)
            .GroupBy(row => row.AccessTaskId!.Value)
            .ToDictionary(group => group.Key, group => group.Max(row => row.Id));

        return rows.Where(row => row.Status == ExecutionQueueStatuses.Failed
                && (rootClosed || closed.Contains(row.Id) || superseded.Contains(row.Id)
                    || row.AccessTaskId is long accessTaskId && latestAccessAttempt[accessTaskId] != row.Id))
            .Select(row => row.Id).ToHashSet();
    }

    public static ExecutionQueueChildSummaryDto? Summary(IReadOnlyCollection<ExecutionQueueDescendantRow> rows,
        IReadOnlySet<long> historicalFailures)
    {
        if (rows.Count == 0) return null;
        var supersededAttemptIds = rows
            .Where(row => row.IsDetachedRetry)
            .Select(row => row.ParentId)
            .ToHashSet();
        var currentRows = rows.Where(row => !supersededAttemptIds.Contains(row.Id)).ToArray();
        return new(
            Total: currentRows.Length,
            Pending: currentRows.Count(row => row.Status is ExecutionQueueStatuses.Queued
                or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Retry),
            Running: currentRows.Count(row => row.Status == ExecutionQueueStatuses.Running),
            Paused: currentRows.Count(row => row.Status == ExecutionQueueStatuses.Paused),
            Completed: currentRows.Count(row => row.Status == ExecutionQueueStatuses.Completed),
            Failed: currentRows.Count(row => row.Status == ExecutionQueueStatuses.Failed),
            Rejected: currentRows.Count(row => row.Status == ExecutionQueueStatuses.Rejected),
            Cancelled: currentRows.Count(row => row.Status == ExecutionQueueStatuses.Cancelled),
            FirstUnfinishedChildPublicId: currentRows
                .Where(row => row.Status is not (ExecutionQueueStatuses.Completed
                    or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Rejected
                    or ExecutionQueueStatuses.Cancelled))
                .OrderBy(row => row.Depth)
                .ThenBy(row => row.Id)
                .Select(row => (Guid?)row.PublicId)
                .FirstOrDefault(),
            FirstFailedChildPublicId: currentRows
                .Where(row => row.Status == ExecutionQueueStatuses.Rejected
                    || row.Status == ExecutionQueueStatuses.Failed && !historicalFailures.Contains(row.Id))
                .OrderBy(row => row.Depth)
                .ThenBy(row => row.Id)
                .Select(row => (Guid?)row.PublicId)
                .FirstOrDefault())
        {
            FailedRequiringAttention = currentRows.Count(row => row.Status == ExecutionQueueStatuses.Failed
                && !historicalFailures.Contains(row.Id)),
            HistoricalFailed = historicalFailures.Count
        };
    }
}
