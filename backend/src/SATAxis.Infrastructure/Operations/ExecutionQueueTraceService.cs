using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ExecutionQueueTraceService(SataxisDbContext db, IExecutionQueueService? executionQueue = null) : IExecutionQueueTraceService
{
    private const string HistoricalFailureStatus = "HistoricalFailure";

    public async Task<ExecutionQueueTracePage?> GetAsync(Guid queueItemId, string section = "tasks",
        int page = 1, int pageSize = 20, CancellationToken cancellationToken = default,
        string? sortBy = null, string? sortDir = null, string? search = null, string? status = null,
        bool directChildrenOnly = false)
    {
        if (section is not ("tasks" or "jobs" or "origins"))
            throw new InvalidOperationException("La sección de trazabilidad debe ser tareas, trabajos o cambios asociados.");
        var visibleJobs = AvailableProductQueries.Queue(db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters(), db);
        var current = await visibleJobs.SingleOrDefaultAsync(x => x.PublicId == queueItemId && !x.IsDeleted, cancellationToken);
        if (current is null) return null;
        var originLinks = db.Set<AccessRemediationTaskOrigin>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted);
        var linkedTaskIds = originLinks.Where(x => x.ExecutionQueueItemId == current.Id)
            .Select(x => x.AccessRemediationTaskId);
        var ownsTask = current.EntityType == nameof(AccessRemediationTask) && current.EntityId.HasValue;
        var tasks = db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => linkedTaskIds.Contains(x.Id) || ownsTask && x.Id == current.EntityId);
        var taskIds = tasks.Select(x => x.Id);
        var descendantsByRoot = await ExecutionQueueDescendantQuery.LoadAsync(
            db,
            new[] { current.Id },
            cancellationToken);
        var descendants = descendantsByRoot.GetValueOrDefault(current.Id)
            ?? Array.Empty<ExecutionQueueDescendantRow>();
        var descendantIds = descendants.Select(x => x.Id).ToArray();
        var descendantDepths = descendants.ToDictionary(x => x.Id, x => x.Depth);
        var closedScopes = await ExecutionQueueDescendantQuery.LoadClosedFailuresAsync(db, descendantsByRoot, cancellationToken);
        var historicalJobIds = ExecutionQueueDescendantQuery.HistoricalFailureIds(current.Id, descendants, closedScopes).ToArray();
        var jobs = visibleJobs
            .Where(x => !x.IsDeleted && x.Id != current.Id && (descendantIds.Contains(x.Id)
                || x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue && taskIds.Contains(x.EntityId.Value)));
        var originIds = originLinks.Where(x => taskIds.Contains(x.AccessRemediationTaskId))
            .Select(x => x.ExecutionQueueItemId);
        var origins = visibleJobs
            .Where(x => !x.IsDeleted && x.Id != current.Id
                && (originIds.Contains(x.Id) || x.Id == current.ParentExecutionQueueItemId));
        var parentId = current.ParentExecutionQueueItemId.HasValue
            ? await visibleJobs.Where(x => x.Id == current.ParentExecutionQueueItemId.Value)
                .Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(cancellationToken)
            : null;

        var taskCounts = await tasks.GroupBy(x => new
            {
                Kind = x.TechnicalRoleId.HasValue || x.TechnicalPermissionId.HasValue ? "Access"
                    : x.RemediationType == "GovernedAccountResolveOrLink" ? "Identity" : "Other",
                Status = x.IsDeleted ? "Deleted" : x.Status
            })
            .Select(x => new { x.Key.Kind, x.Key.Status, Count = x.Count() }).ToListAsync(cancellationToken);
        var jobCounts = await jobs.GroupBy(x => historicalJobIds.Contains(x.Id) ? HistoricalFailureStatus : x.Status)
            .Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(cancellationToken);
        var originCount = await origins.CountAsync(cancellationToken);
        var persons = await tasks.Where(x => x.PersonId.HasValue).Select(x => x.PersonId).Distinct()
            .CountAsync(cancellationToken);
        var taskCount = taskCounts.Sum(x => x.Count);
        var jobCount = jobCounts.Sum(x => x.Count);
        var summary = new ExecutionQueueTraceSummary(
            await originLinks.AnyAsync(x => x.ExecutionQueueItemId == current.Id || ownsTask && x.AccessRemediationTaskId == current.EntityId, cancellationToken)
                || current.ParentExecutionQueueItemId.HasValue || jobCount > 0,
            persons, taskCount, jobCount, originCount,
            taskCounts.Where(x => x.Kind == "Access").ToDictionary(x => x.Status, x => x.Count),
            taskCounts.Where(x => x.Kind == "Identity").ToDictionary(x => x.Status, x => x.Count),
            taskCounts.Where(x => x.Kind == "Other").ToDictionary(x => x.Status, x => x.Count),
            jobCounts.ToDictionary(x => x.Status, x => x.Count));

        var visibleJobCounts = jobCounts;
        if (section == "jobs" && directChildrenOnly)
        {
            jobs = jobs.Where(x => x.ParentExecutionQueueItemId == current.Id);
            visibleJobCounts = await jobs.GroupBy(x => historicalJobIds.Contains(x.Id) ? HistoricalFailureStatus : x.Status)
                .Select(x => new { Status = x.Key, Count = x.Count() }).ToListAsync(cancellationToken);
        }
        var availableStatuses = section == "tasks" ? taskCounts.Select(x => x.Status).Distinct().ToArray()
            : section == "jobs" ? visibleJobCounts.Select(x => x.Status).ToArray()
            : await origins.Select(x => x.Status).Distinct().ToArrayAsync(cancellationToken);
        var text = search?.Trim() ?? "";
        var state = status?.Trim() ?? "";
        tasks = FilterTasks(tasks, text, state);
        var historyFilter = state.Equals(HistoricalFailureStatus, StringComparison.OrdinalIgnoreCase);
        if (historyFilter)
            jobs = jobs.Where(x => historicalJobIds.Contains(x.Id));
        else if (state.Equals(ExecutionQueueStatuses.Failed, StringComparison.OrdinalIgnoreCase))
            jobs = jobs.Where(x => !historicalJobIds.Contains(x.Id));
        jobs = FilterJobs(jobs, text, historyFilter ? "" : state);
        origins = FilterJobs(origins, text, state);
        var total = text.Length == 0 && state.Length == 0
            ? section == "tasks" ? taskCount : section == "jobs" ? visibleJobCounts.Sum(x => x.Count) : originCount
            : section == "tasks" ? await tasks.CountAsync(cancellationToken)
                : section == "jobs" ? await jobs.CountAsync(cancellationToken) : await origins.CountAsync(cancellationToken);
        pageSize = Math.Clamp(pageSize, 1, 100);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
        var skip = (page - 1) * pageSize;
        IReadOnlyList<ExecutionQueueTraceItem> items;
        if (section == "tasks")
        {
            var normalizedSort = sortBy?.ToLowerInvariant();
            var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
            IQueryable<AccessRemediationTask> taskPage = normalizedSort switch
            {
                "createdat" => descending
                    ? tasks.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                    : tasks.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
                "executedat" => descending
                    ? tasks.OrderBy(x => x.ExecutedAt == null).ThenByDescending(x => x.ExecutedAt).ThenBy(x => x.Id)
                    : tasks.OrderBy(x => x.ExecutedAt == null).ThenBy(x => x.ExecutedAt).ThenBy(x => x.Id),
                _ => ExecutionQueueTraceOrdering.Tasks(tasks, db.Persons.AsNoTracking().IgnoreQueryFilters(),
                    normalizedSort, descending)
            };
            var rows = await taskPage.Skip(skip).Take(pageSize).Select(x => new { x.PersonId,
                Item = new ExecutionQueueTraceItem(x.PublicId, "task", x.TaskNumber, x.RemediationType,
                    x.IsDeleted ? "Deleted" : x.Status, "Operación asociada", null, x.CreatedAt, null, null, x.ExecutedAt) })
                .ToListAsync(cancellationToken);
            var people = await PeopleAsync(rows.Where(row => row.PersonId.HasValue).Select(row => row.PersonId!.Value), cancellationToken);
            items = rows.Select(row => row.Item with
                { PersonReference = row.PersonId.HasValue ? people.GetValueOrDefault(row.PersonId.Value) : null }).ToArray();
        }
        else if (section == "jobs")
            items = await QueueItemsAsync(jobs, "job", current.Id, skip, pageSize, sortBy, sortDir,
                cancellationToken, descendantDepths, historicalJobIds.ToHashSet());
        else
            items = await QueueItemsAsync(origins, "origin", current.ParentExecutionQueueItemId, skip, pageSize, sortBy, sortDir, cancellationToken);
        return new ExecutionQueueTracePage(current.PublicId, parentId, current.Status, section, summary,
            new PagedResult<ExecutionQueueTraceItem>(items, total, page, pageSize))
            { AvailableStatuses = availableStatuses.OrderBy(x => x).ToArray() };
    }

    private async Task<IReadOnlyList<ExecutionQueueTraceItem>> QueueItemsAsync(
        IQueryable<ExecutionQueueItem> query, string kind, long? relatedId,
        int skip, int pageSize, string? sortBy, string? sortDir, CancellationToken cancellationToken,
        IReadOnlyDictionary<long, int>? descendantDepths = null, IReadOnlySet<long>? historicalJobIds = null)
    {
        var normalizedSort = sortBy?.ToLowerInvariant();
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        IQueryable<ExecutionQueueItem> ordered = normalizedSort switch
        {
            "createdat" => descending
                ? query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
            "startedat" => descending
                ? query.OrderBy(x => x.StartedAt == null).ThenByDescending(x => x.StartedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.StartedAt == null).ThenBy(x => x.StartedAt).ThenBy(x => x.Id),
            "finishedat" => descending
                ? query.OrderBy(x => x.FinishedAt == null).ThenByDescending(x => x.FinishedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.FinishedAt == null).ThenBy(x => x.FinishedAt).ThenBy(x => x.Id),
            _ => ExecutionQueueTraceOrdering.Queue(query, db.Persons.AsNoTracking().IgnoreQueryFilters(),
                kind, relatedId, normalizedSort, descending)
        };
        var governedJobTypes = GovernedExecutionQueueJobTypes.All.ToArray();
        var rows = await ordered.Skip(skip).Take(pageSize).Select(x => new
        {
            x.Id, x.PublicId, x.EntityType, x.EntityId, x.ParentExecutionQueueItemId,
            x.JobType, x.OperationType, x.Status, x.CreatedAt, x.StartedAt, x.FinishedAt,
            PayloadJson = governedJobTypes.Contains(x.JobType)
                || x.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation
                || ((x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || x.JobType == ExecutionQueueTypes.GrantPermission || x.JobType == ExecutionQueueTypes.RevokePermission)
                    && (x.EntityId == null || x.EntityId <= 0 || x.EntityType != nameof(AccessRemediationTask)))
                ? x.PayloadJson : "{}"
        }).ToListAsync(cancellationToken);
        var taskIdsByJob = rows.Where(row => ExecutionQueueOperationLabels.UsesAccessTask(row.JobType))
            .ToDictionary(row => row.Id, row => AccessRemediationQueueReference.ResolveTaskId(
                row.EntityType, row.EntityId, row.PayloadJson));
        var taskIds = taskIdsByJob.Values.Where(id => id > 0).Distinct().ToArray();
        var remediationTypes = taskIds.Length == 0
            ? new Dictionary<long, string>()
            : await db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                .Where(task => !task.IsDeleted && taskIds.Contains(task.Id))
                .ToDictionaryAsync(task => task.Id, task => task.RemediationType, cancellationToken);
        var personIds = rows.Where(x => x.EntityType == nameof(Person) && x.EntityId.HasValue)
            .Select(x => x.EntityId!.Value).Distinct().ToArray();
        var people = await PeopleAsync(personIds, cancellationToken);
        var capabilities = kind == "job" && executionQueue is not null
            ? await executionQueue.GetActionCapabilitiesAsync(rows.Where(x => historicalJobIds?.Contains(x.Id) != true)
                .Select(x => x.PublicId).ToArray(), cancellationToken)
            : new Dictionary<Guid, ExecutionQueueActionCapabilitiesDto?>();
        return rows.Select(x => QueueItem(x.Id, x.PublicId, x.ParentExecutionQueueItemId,
            x.JobType, ExecutionQueueOperationLabels.Resolve(x.JobType, x.OperationType, x.EntityType, x.PayloadJson,
                remediationTypes.GetValueOrDefault(taskIdsByJob.GetValueOrDefault(x.Id))),
            x.Status, x.CreatedAt, x.StartedAt, x.FinishedAt, kind, relatedId,
            x.EntityType == nameof(Person) && x.EntityId.HasValue ? people.GetValueOrDefault(x.EntityId.Value) : null,
            descendantDepths is not null && descendantDepths.TryGetValue(x.Id, out var depth) ? depth : null)
            with
            {
                ActionCapabilities = capabilities.GetValueOrDefault(x.PublicId),
                IsHistoricalFailure = historicalJobIds?.Contains(x.Id) == true
            }).ToArray();
    }

    private static ExecutionQueueTraceItem QueueItem(long id, Guid publicId, long? parentId,
        string jobType, string? operationLabel, string status, DateTimeOffset createdAt, DateTimeOffset? startedAt,
        DateTimeOffset? finishedAt, string kind, long? relatedId, ExecutionQueueResourceReferenceDto? person,
        int? descendantDepth = null)
    {
        var relationship = kind == "job"
            ? descendantDepth.HasValue
                ? descendantDepth.Value == 1 ? "Trabajo derivado" : $"Trabajo derivado · Nivel {descendantDepth.Value}"
                : parentId == relatedId ? "Trabajo derivado" : "Trabajo de una operación asociada"
            : id == relatedId ? "Trabajo de origen" : "Otro cambio asociado";
        return new ExecutionQueueTraceItem(publicId, kind, operationLabel ?? string.Empty, jobType, status, relationship,
            person, createdAt, startedAt, finishedAt, null);
    }

    private static ExecutionQueueResourceReferenceDto PersonReference(Guid publicId, string? firstName,
        string? lastName, string? employeeNumber) => new(nameof(Person), publicId,
        string.Join(' ', new[] { firstName, lastName }.Where(value => !string.IsNullOrWhiteSpace(value))),
        string.IsNullOrWhiteSpace(employeeNumber) ? string.Empty : $"Legajo {employeeNumber}");

    private async Task<Dictionary<long, ExecutionQueueResourceReferenceDto>> PeopleAsync(IEnumerable<long> ids, CancellationToken cancellationToken)
    {
        var personIds = ids.Distinct().ToArray();
        var people = await db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => personIds.Contains(person.Id))
            .Select(person => new { person.Id, person.PublicId, person.FirstName, person.LastName, person.EmployeeNumber }).ToListAsync(cancellationToken);
        return people.ToDictionary(person => person.Id, person => PersonReference(person.PublicId,
            person.FirstName, person.LastName, person.EmployeeNumber));
    }
}
