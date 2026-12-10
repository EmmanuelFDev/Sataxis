using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ExecutionQueueTraceService
{
    public async Task<ExecutionQueueFailurePage?> GetFailuresAsync(Guid queueItemId,
        int page = 1, int pageSize = 20, bool includeHistorical = false, string? search = null,
        CancellationToken cancellationToken = default)
    {
        var root = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(item => item.PublicId == queueItemId && !item.IsDeleted, cancellationToken);
        if (root is null) return null;

        var descendantMap = await ExecutionQueueDescendantQuery.LoadAsync(
            db, [root.Id], cancellationToken, includeDetachedRetries: true);
        var descendants = descendantMap.GetValueOrDefault(root.Id) ?? [];
        if (descendants.Count == 0)
            return EmptyFailurePage(root.PublicId, page, pageSize);

        var descendantIds = descendants.Select(row => row.Id).ToArray();
        var closedScopes = await ExecutionQueueDescendantQuery.LoadClosedFailuresAsync(db, descendantMap, cancellationToken);
        var historicalIds = ExecutionQueueDescendantQuery.HistoricalFailureIds(root.Id, descendants, closedScopes);
        var rows = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(item => descendantIds.Contains(item.Id) && !item.IsDeleted
                && item.Status == ExecutionQueueStatuses.Failed)
            .Select(item => new FailureRow(
                item.Id,
                item.PublicId,
                item.ParentExecutionQueueItemId,
                item.JobType,
                item.OperationType,
                item.Status,
                item.EntityType,
                item.EntityId,
                item.PayloadJson,
                item.ErrorMessage,
                item.CorrelationId,
                item.Attempts,
                item.MaxAttempts,
                item.FinishedAt))
            .ToListAsync(cancellationToken);

        bool IsClosed(FailureRow row) => closedScopes.Contains(root.Id) || closedScopes.Contains(row.Id);

        var currentFailed = rows
            .Where(row => row.Status == ExecutionQueueStatuses.Failed && !historicalIds.Contains(row.Id))
            .ToArray();
        var currentFailedIds = currentFailed.Select(row => row.Id).ToHashSet();
        var parentById = descendants.ToDictionary(row => row.Id, row => row.ParentId);
        var propagatedFailureIds = new HashSet<long>();
        foreach (var failed in currentFailed)
        {
            var ancestorId = parentById.GetValueOrDefault(failed.Id);
            var visited = new HashSet<long>();
            while (ancestorId != root.Id && visited.Add(ancestorId))
            {
                if (currentFailedIds.Contains(ancestorId)) propagatedFailureIds.Add(ancestorId);
                if (!parentById.TryGetValue(ancestorId, out ancestorId)) break;
            }
        }

        var currentCauses = currentFailed
            .Where(row => !propagatedFailureIds.Contains(row.Id))
            .ToArray();
        var historicalFailures = rows
            .Where(row => row.Status == ExecutionQueueStatuses.Failed && historicalIds.Contains(row.Id))
            .ToArray();
        var visible = (includeHistorical
                ? currentCauses.Concat(historicalFailures)
                : currentCauses)
            .OrderBy(row => historicalIds.Contains(row.Id))
            .ThenByDescending(row => row.FinishedAt)
            .ThenByDescending(row => row.Id)
            .ToArray();

        var taskIdsByRow = visible.ToDictionary(
            row => row.Id,
            row => AccessRemediationQueueReference.ResolveTaskId(
                row.EntityType, row.EntityId, row.PayloadJson));
        var taskIds = taskIdsByRow.Values.Where(id => id > 0).Distinct().ToArray();
        var taskMetadata = taskIds.Length == 0
            ? new Dictionary<long, FailureTaskMetadata>()
            : await db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                .Where(task => !task.IsDeleted && taskIds.Contains(task.Id))
                .Select(task => new FailureTaskMetadata(
                    task.Id, task.TaskNumber, task.RemediationType, task.PersonId))
                .ToDictionaryAsync(task => task.Id, cancellationToken);
        var personIds = taskMetadata.Values
            .Where(task => task.PersonId.HasValue)
            .Select(task => task.PersonId!.Value)
            .Concat(visible.Where(row => row.EntityType == nameof(Person) && row.EntityId.HasValue)
                .Select(row => row.EntityId!.Value))
            .Distinct()
            .ToArray();
        var people = await PeopleAsync(personIds, cancellationToken);

        FailureTaskMetadata? TaskFor(FailureRow row)
            => taskMetadata.GetValueOrDefault(taskIdsByRow.GetValueOrDefault(row.Id));
        ExecutionQueueResourceReferenceDto? PersonFor(FailureRow row)
        {
            var task = TaskFor(row);
            if (task?.PersonId is long taskPersonId)
                return people.GetValueOrDefault(taskPersonId);
            return row.EntityType == nameof(Person) && row.EntityId is long entityPersonId
                ? people.GetValueOrDefault(entityPersonId)
                : null;
        }
        string LabelFor(FailureRow row)
        {
            var task = TaskFor(row);
            return ExecutionQueueOperationLabels.Resolve(
                    row.JobType, row.OperationType, row.EntityType, row.PayloadJson, task?.RemediationType)
                ?? row.JobType;
        }

        var normalizedSearch = search?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            visible = visible.Where(row =>
                {
                    var task = TaskFor(row);
                    var person = PersonFor(row);
                    return ContainsSearch(LabelFor(row), normalizedSearch)
                    || ContainsSearch(row.JobType, normalizedSearch)
                    || ContainsSearch(row.OperationType, normalizedSearch)
                    || ContainsSearch(row.EntityType, normalizedSearch)
                    || ContainsSearch(row.ErrorMessage, normalizedSearch)
                    || ContainsSearch(row.CorrelationId, normalizedSearch)
                    || ContainsSearch(task?.TaskNumber, normalizedSearch)
                    || ContainsSearch(person?.DisplayName, normalizedSearch)
                    || ContainsSearch(person?.SecondaryText, normalizedSearch)
                    || ContainsSearch(person?.EntityId.ToString(), normalizedSearch);
                })
                .ToArray();
        }

        pageSize = Math.Clamp(pageSize, 1, 100);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)visible.Length / pageSize)));
        var pageRows = visible.Skip((page - 1) * pageSize).Take(pageSize).ToArray();

        var currentCauseIds = currentCauses.Select(row => row.PublicId).ToArray();
        var capabilities = executionQueue is null || currentCauseIds.Length == 0
            ? new Dictionary<Guid, ExecutionQueueActionCapabilitiesDto?>()
            : await FailureCapabilitiesAsync(currentCauseIds, cancellationToken);
        var retryableCount = capabilities.Values.Count(capability => capability?.CanRetry.Allowed == true);
        var depthById = descendants.ToDictionary(row => row.Id, row => row.Depth);
        var items = pageRows.Select(row =>
        {
            var task = TaskFor(row);
            var person = PersonFor(row);
            var depth = depthById.GetValueOrDefault(row.Id);
            var relationship = depth <= 1 ? "Trabajo derivado" : $"Trabajo derivado · Nivel {depth}";
            var message = SanitizeFailureMessage(row.ErrorMessage);
            return new ExecutionQueueFailureItemDto(
                row.PublicId,
                LabelFor(row),
                row.JobType,
                row.Status,
                relationship,
                message,
                ExecutionQueuePublicSerialization.SanitizeText(row.CorrelationId),
                row.Attempts,
                row.MaxAttempts,
                row.FinishedAt,
                historicalIds.Contains(row.Id),
                IsClosed(row),
                task?.TaskNumber ?? string.Empty,
                person,
                historicalIds.Contains(row.Id) ? null : capabilities.GetValueOrDefault(row.PublicId));
        }).ToArray();

        var causes = currentCauses
            .GroupBy(row => SanitizeFailureMessage(row.ErrorMessage), StringComparer.Ordinal)
            .Select(group => new ExecutionQueueFailureCauseDto(group.Key, group.Count()))
            .OrderByDescending(cause => cause.Count)
            .ThenBy(cause => cause.Message, StringComparer.Ordinal)
            .Take(5)
            .ToArray();

        return new ExecutionQueueFailurePage(
            root.PublicId,
            currentFailed.Length,
            currentCauses.Length,
            historicalFailures.Length,
            historicalFailures.Count(IsClosed),
            retryableCount,
            causes,
            new PagedResult<ExecutionQueueFailureItemDto>(items, visible.Length, page, pageSize));
    }

    private static string SanitizeFailureMessage(string errorMessage)
    {
        var sanitized = ExecutionQueuePublicSerialization.SanitizeText(errorMessage).Trim();
        return sanitized.Length == 0
            ? "El trabajo terminó con error sin un mensaje adicional."
            : sanitized;
    }

    private static bool ContainsSearch(string? value, string search)
        => !string.IsNullOrWhiteSpace(value)
            && CultureInfo.GetCultureInfo("es-AR").CompareInfo.IndexOf(
                value, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private async Task<Dictionary<Guid, ExecutionQueueActionCapabilitiesDto?>> FailureCapabilitiesAsync(
        IReadOnlyList<Guid> ids,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, ExecutionQueueActionCapabilitiesDto?>();
        foreach (var chunk in ids.Chunk(200))
        {
            var capabilities = await executionQueue!.GetActionCapabilitiesAsync(chunk, cancellationToken);
            foreach (var (id, capability) in capabilities) result[id] = capability;
        }

        return result;
    }

    private static ExecutionQueueFailurePage EmptyFailurePage(Guid rootId, int page, int pageSize)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);
        return new(rootId, 0, 0, 0, 0, 0, [],
            new PagedResult<ExecutionQueueFailureItemDto>([], 0, Math.Max(1, page), pageSize));
    }

    private sealed record FailureRow(
        long Id,
        Guid PublicId,
        long? ParentId,
        string JobType,
        string OperationType,
        string Status,
        string EntityType,
        long? EntityId,
        string PayloadJson,
        string ErrorMessage,
        string CorrelationId,
        int Attempts,
        int MaxAttempts,
        DateTimeOffset? FinishedAt);

    private sealed record FailureTaskMetadata(
        long Id,
        string TaskNumber,
        string RemediationType,
        long? PersonId);
}
