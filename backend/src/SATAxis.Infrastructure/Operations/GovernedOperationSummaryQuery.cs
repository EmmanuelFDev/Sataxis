using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public static partial class GovernedOperationSummaryQuery
{
    public static async Task<IReadOnlyList<GovernedEntityStateDto>> LatestStatesByEntityAsync<TEntity>(
        SataxisDbContext db,
        string entityType,
        CancellationToken cancellationToken = default
    ) where TEntity : PublicEntity
    {
        var governedJobTypes = GovernedExecutionQueueJobTypes.All.ToArray();
        var entityIds = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted
                           && item.EntityType == entityType
                           && item.EntityId.HasValue
                           && EF.Constant(governedJobTypes).Contains(item.JobType))
            .Select(item => item.EntityId!.Value)
            .Union(db.ModelChangeRequests.AsNoTracking().Where(x => x.EntityType == entityType).Select(x => x.EntityId))
            .ToArrayAsync(cancellationToken);
        var includesRelated = EntityPendingOperationSummaryQuery.Supports(entityType) && entityType != nameof(Company);
        if (entityIds.Length == 0 && !includesRelated)
            return [];

        var entities = await db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(entity => includesRelated || entityIds.Contains(entity.Id))
            .Select(entity => new { entity.Id, entity.PublicId, entity.IsDeleted })
            .ToArrayAsync(cancellationToken);
        var publicIds = entities.ToDictionary(entity => entity.Id, entity => entity.PublicId);
        var summaries = await LatestByEntityAsync(db, entityType, publicIds, cancellationToken);
        var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(db, entityType, publicIds, summaries, cancellationToken);

        return entities
            .Select(entity => new GovernedEntityStateDto(
                entity.PublicId,
                entity.IsDeleted,
                summaries.GetValueOrDefault(entity.Id) ?? [])
            { PendingOperations = pending.GetValueOrDefault(entity.Id) ?? [] })
            .Where(state => state.GovernedOperations.Count > 0 || state.PendingOperations.Count > 0)
            .ToArray();
    }

    public static async Task<IReadOnlyList<GovernedEntityStateDto>> LatestStatesByEntityAsync<TEntity>(
        SataxisDbContext db,
        string entityType,
        IReadOnlyCollection<Guid> requestedPublicIds,
        CancellationToken cancellationToken = default
    ) where TEntity : PublicEntity
        => await StatesByEntityAsync<TEntity>(
            db,
            entityType,
            requestedPublicIds,
            includeEmptyStates: false,
            cancellationToken);

    public static async Task<IReadOnlyList<GovernedEntityStateDto>> CurrentStatesByEntityAsync<TEntity>(
        SataxisDbContext db,
        string entityType,
        IReadOnlyCollection<Guid> requestedPublicIds,
        CancellationToken cancellationToken = default
    ) where TEntity : PublicEntity
        => await StatesByEntityAsync<TEntity>(
            db,
            entityType,
            requestedPublicIds,
            includeEmptyStates: true,
            cancellationToken);

    private static async Task<IReadOnlyList<GovernedEntityStateDto>> StatesByEntityAsync<TEntity>(
        SataxisDbContext db,
        string entityType,
        IReadOnlyCollection<Guid> requestedPublicIds,
        bool includeEmptyStates,
        CancellationToken cancellationToken
    ) where TEntity : PublicEntity
    {
        var publicIds = requestedPublicIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();
        if (publicIds.Length == 0)
            return [];

        var entities = await db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(entity => publicIds.Contains(entity.PublicId))
            .Select(entity => new { entity.Id, entity.PublicId, entity.IsDeleted })
            .ToArrayAsync(cancellationToken);
        var publicIdsByInternalId = entities.ToDictionary(entity => entity.Id, entity => entity.PublicId);
        var summaries = await LatestByEntityAsync(db, entityType, publicIdsByInternalId, cancellationToken);
        var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(db, entityType, publicIdsByInternalId, summaries, cancellationToken);

        return entities
            .Select(entity => new GovernedEntityStateDto(
                entity.PublicId,
                entity.IsDeleted,
                summaries.GetValueOrDefault(entity.Id) ?? [])
            { PendingOperations = pending.GetValueOrDefault(entity.Id) ?? [] })
            .Where(state => includeEmptyStates
                || state.GovernedOperations.Count > 0
                || state.PendingOperations.Count > 0)
            .ToArray();
    }

    public static Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LatestByEntityAsync(
        SataxisDbContext db,
        string entityType,
        IReadOnlyDictionary<long, Guid> entityPublicIds,
        CancellationToken cancellationToken = default
    )
    {
        return LatestByEntityAsync(
            // Esta proyección también se consulta desde transacciones de negocio abiertas.
            ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            AccessRemediationDependencyQuery.SapAttemptsReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            ExecutionQueueDependencyQuery.ResourcesReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            entityType,
            entityPublicIds,
            cancellationToken, readContext: db);
    }

    public static Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LatestByEntityAsync(
        IApplicationDataSession db,
        string entityType,
        IReadOnlyDictionary<long, Guid> entityPublicIds,
        CancellationToken cancellationToken = default
    )
    {
        if (db is EfApplicationDataSession ef)
            return LatestByEntityAsync(ef.Context, entityType, entityPublicIds, cancellationToken);
        return LatestByEntityAsync(
            db.QueryAll<ExecutionQueueItem>().AsNoTracking(),
            db.QueryAll<AccessRemediationTask>().AsNoTracking(),
            db.QueryAll<SapRoleWriteAttempt>().AsNoTracking(),
            db.QueryAll<ExecutionQueueItemResource>().AsNoTracking(),
            entityType,
            entityPublicIds,
            cancellationToken);
    }

    // Sólo para consumidores históricos explícitos. Las proyecciones operativas siguen filtrando pendientes.
    internal static Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> HistoryByEntityAsync(
        SataxisDbContext db, string entityType, IReadOnlyDictionary<long, Guid> entityPublicIds,
        CancellationToken cancellationToken = default)
        => LatestByEntityAsync(
            ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            AccessRemediationDependencyQuery.SapAttemptsReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            ExecutionQueueDependencyQuery.ResourcesReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            entityType, entityPublicIds, cancellationToken, includeHistory: true, readContext: db);

    private static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LatestByEntityAsync(
        IQueryable<ExecutionQueueItem> queueItems,
        IQueryable<AccessRemediationTask> accessTasks,
        IQueryable<SapRoleWriteAttempt> sapAttempts,
        IQueryable<ExecutionQueueItemResource> resources,
        string entityType,
        IReadOnlyDictionary<long, Guid> entityPublicIds,
        CancellationToken cancellationToken,
        bool includeHistory = false,
        SataxisDbContext? readContext = null
    )
    {
        if (entityPublicIds.Count == 0)
            return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();

        var entityIds = entityPublicIds.Keys.ToArray();
        var governedJobTypes = GovernedExecutionQueueJobTypes.All.ToArray();
        // Un trabajo antiguo puede conservar nietos activos aunque su hijo directo ya haya terminado.
        // Leer las raíces de las entidades solicitadas y resolver la descendencia por niveles.
        var entityQueue = readContext is null ? queueItems.Where(item => item.EntityType == entityType
                && item.EntityId.HasValue && entityIds.Contains(item.EntityId.Value))
            : ExecutionQueueDependencyQuery.ReadCommittedForEntities(readContext, entityType, entityIds).AsNoTracking().IgnoreQueryFilters();
        if (readContext is not null)
            entityQueue = entityQueue.Where(item => !readContext.ModelChangeRequests.Any(request => request.ExecutionQueueItemId == item.Id));
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> jobs;
        if (readContext?.Database.IsSqlServer() == true)
            jobs = await ReadVisibleSummariesInWindowsAsync(entityQueue.Where(item => !item.IsDeleted && EF.Constant(governedJobTypes).Contains(item.JobType)),
                queueItems, accessTasks, sapAttempts, resources, entityPublicIds, includeHistory, readContext, cancellationToken);
        else
        {
            var tasks = await entityQueue.Where(item => !item.IsDeleted && EF.Constant(governedJobTypes).Contains(item.JobType))
                .ToListAsync(cancellationToken);
            var snapshots = await ProjectAsync(queueItems, accessTasks, sapAttempts, resources, tasks, entityPublicIds, [], [], [], [], cancellationToken, readContext);
            jobs = snapshots.Where(row => includeHistory || GovernedOperationSummaryFactory.ShouldExpose(row.Summary))
                .GroupBy(row => row.Task.EntityId!.Value)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<GovernedOperationSummaryDto>)group.Select(row => row.Summary)
                    .OrderBy(GovernedOperationPresentation.Priority).ThenByDescending(x => x.EntitySequence)
                    .ThenByDescending(x => x.RequestedAt).ThenBy(x => x.TaskId).ToArray());
        }
        if (readContext is null) return jobs;
        var local = new Dictionary<long, List<GovernedOperationSummaryDto>>();
        using var retained = ReportProjectionRetentionBudget.BeginIfNone();
        await VisitRequestWindowsAsync(readContext, entityType, entityPublicIds, includeHistory, (rows, _) =>
        {
            foreach (var row in rows)
            {
                if (!local.TryGetValue(row.EntityId, out var group)) local[row.EntityId] = group = [];
                ReportProjectionRetentionBudget.Charge(row.Summary);
                group.Add(row.Summary);
            }
            return Task.CompletedTask;
        }, cancellationToken);
        if (local.Count == 0) return jobs;
        var merged = jobs.ToDictionary(pair => pair.Key, pair => pair.Value);
        foreach (var (id, rows) in local)
            merged[id] = rows.Concat(jobs.GetValueOrDefault(id) ?? []).OrderBy(GovernedOperationPresentation.Priority)
                .ThenByDescending(x => x.RequestedAt).ThenBy(x => x.TaskId).ToArray();
        return merged;
    }

    private static async Task<IReadOnlyDictionary<long,IReadOnlyList<GovernedOperationSummaryDto>>> ReadVisibleSummariesInWindowsAsync(
        IQueryable<ExecutionQueueItem> candidates, IQueryable<ExecutionQueueItem> queueItems, IQueryable<AccessRemediationTask> accessTasks,
        IQueryable<SapRoleWriteAttempt> sapAttempts, IQueryable<ExecutionQueueItemResource> resources,
        IReadOnlyDictionary<long,Guid> entityPublicIds, bool includeHistory, SataxisDbContext db, CancellationToken ct)
    {
        using var retained=ReportProjectionRetentionBudget.BeginIfNone();
        var visible = new Dictionary<long,List<GovernedOperationSummaryDto>>();
        await VisitSummaryWindowsAsync(candidates,queueItems,accessTasks,sapAttempts,resources,entityPublicIds,db,
            (snapshots,_)=>
            {
                foreach(var row in snapshots.Where(row=>includeHistory||GovernedOperationSummaryFactory.ShouldExpose(row.Summary)))
                {
                    var entityId=row.Task.EntityId!.Value;
                    if(!visible.TryGetValue(entityId,out var summaries)) visible[entityId]=summaries=[];
                    ReportProjectionRetentionBudget.Charge(row.Summary);
                    summaries.Add(row.Summary);
                }
                return Task.CompletedTask;
            },ct, summaryOnly: true);
        return visible.ToDictionary(pair=>pair.Key,pair=>(IReadOnlyList<GovernedOperationSummaryDto>)pair.Value
            .OrderBy(GovernedOperationPresentation.Priority).ThenByDescending(summary=>summary.EntitySequence)
            .ThenByDescending(summary=>summary.RequestedAt).ThenBy(summary=>summary.TaskId).ToArray());
    }

    private static async Task VisitSummaryWindowsAsync(IQueryable<ExecutionQueueItem> candidates,
        IQueryable<ExecutionQueueItem> queueItems,IQueryable<AccessRemediationTask> accessTasks,
        IQueryable<SapRoleWriteAttempt> sapAttempts,IQueryable<ExecutionQueueItemResource> resources,
        IReadOnlyDictionary<long,Guid> entityPublicIds,SataxisDbContext db,
        Func<IReadOnlyList<GovernedOperationWorkSnapshot>,CancellationToken,Task> consume,CancellationToken ct, bool summaryOnly = false)
    {
        long? cursor = null; var size = 512;
        while (true)
        {
            using var budget = ReportReadBudget.Begin();
            List<ExecutionQueueItem> tasks;
            long[] ids;
            IReadOnlyList<GovernedOperationWorkSnapshot> snapshots;
            try
            {
                var window = candidates;
                if (cursor.HasValue) { var before = cursor.Value; window = window.Where(item => item.Id < before); }
                // Recorrer desde el ID mayor deja fuera nuevas raíces que lleguen después.
                // No eliminar raíces completadas: pueden conservar nietos o reintentos activos.
                ids = await window.OrderByDescending(item => item.Id).Select(item => item.Id).Take(size).ToArrayAsync(ct);
                if (ids.Length == 0) break;
                // Elegir claves antes de leer JSON evita ordenar filas históricas anchas en SQL.
                var byId = (await ExecutionQueueDependencyQuery.ReadCommittedForIds(db,ids).AsNoTracking()
                    .IgnoreQueryFilters().ToListAsync(ct)).ToDictionary(item => item.Id);
                tasks = ids.Where(byId.ContainsKey).Select(id => byId[id]).Where(task => !task.IsDeleted).ToList();
                snapshots = await ProjectAsync(queueItems,accessTasks,sapAttempts,resources,tasks,entityPublicIds,[],[],[],[],ct,db, summaryOnly);
                await consume(snapshots,ct);
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1,size / 2); continue; }
            cursor = ids[^1];
            if (ids.Length < size) break;
            if (budget.HasSpareCapacity) size = Math.Min(4096,size * 2);
        }
    }

    internal static async Task<IReadOnlyDictionary<long, ExecutionQueueItem>> WithAncestorsAsync(
        SataxisDbContext db, IReadOnlyCollection<ExecutionQueueItem> tasks, CancellationToken cancellationToken)
    {
        var result = tasks.Where(task => task.Id > 0).DistinctBy(task => task.Id).ToDictionary(task => task.Id);
        var frontier = tasks.Where(task => task.ParentExecutionQueueItemId.HasValue)
            .Select(task => task.ParentExecutionQueueItemId!.Value).Where(id => !result.ContainsKey(id)).Distinct().ToArray();
        while (frontier.Length > 0)
        {
            var parents = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, frontier)
                .AsNoTracking().IgnoreQueryFilters().ToArrayAsync(cancellationToken);
            foreach (var parent in parents) result.TryAdd(parent.Id, parent);
            frontier = parents.Where(task => task.ParentExecutionQueueItemId.HasValue)
                .Select(task => task.ParentExecutionQueueItemId!.Value).Where(id => !result.ContainsKey(id)).Distinct().ToArray();
        }
        return result;
    }

    internal static ExecutionQueueItem OutermostGovernedTask(ExecutionQueueItem task,
        IReadOnlyDictionary<long, ExecutionQueueItem> ancestors)
    {
        var result = task;
        var visited = new HashSet<long> { task.Id };
        while (task.ParentExecutionQueueItemId.HasValue && ancestors.TryGetValue(task.ParentExecutionQueueItemId.Value, out var parent))
        {
            if (!visited.Add(parent.Id)) throw new InvalidOperationException("La cadena de trabajos gobernados es circular.");
            if (!parent.IsDeleted && GovernedExecutionQueueJobTypes.Contains(parent.JobType)) result = parent;
            task = parent;
        }
        return result;
    }

    internal static async Task<IReadOnlyList<GovernedOperationWorkSnapshot>> ForTasksAsync(
        SataxisDbContext db, IReadOnlyCollection<long> taskIds, bool includeTrackedChanges,
        CancellationToken cancellationToken, IReadOnlyCollection<ExecutionQueueItem>? loadedTasks = null, bool summaryOnly = false)
    {
        if (taskIds.Count == 0) return [];
        var queue = ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters();
        if (loadedTasks is not null && includeTrackedChanges)
            throw new InvalidOperationException("La reutilización de una ventana sólo admite lecturas sin cambios pendientes.");
        var tasks = loadedTasks?.ToList() ?? await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, taskIds)
            .AsNoTracking().IgnoreQueryFilters().ToListAsync(cancellationToken);
        if (loadedTasks is not null)
        {
            var requested = taskIds.ToHashSet();
            if (tasks.Count != requested.Count || tasks.Any(task => !requested.Contains(task.Id)))
                throw new InvalidOperationException("La ventana de tareas no contiene las claves solicitadas completas.");
        }
        var trackedQueue = includeTrackedChanges
            ? db.ChangeTracker.Entries<ExecutionQueueItem>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified)
                .Select(entry => new TrackedQueueRow(entry.Entity, entry.Property(item => item.Id).CurrentValue,
                    entry.Property(item => item.ParentExecutionQueueItemId).CurrentValue)).ToArray() : [];
        foreach (var tracked in trackedQueue.Where(item => taskIds.Contains(item.Id)))
        {
            tasks.RemoveAll(item => item.Id == tracked.Id);
            tasks.Add(tracked.Item);
        }
        tasks.RemoveAll(item => item.IsDeleted);
        var trackedAccess = includeTrackedChanges
            ? db.ChangeTracker.Entries<AccessRemediationTask>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified)
                .Select(entry => entry.Entity).ToArray() : [];
        return await ProjectAsync(queue,
            AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            AccessRemediationDependencyQuery.SapAttemptsReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            ExecutionQueueDependencyQuery.ResourcesReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
            tasks, new Dictionary<long, Guid>(), trackedQueue, trackedAccess,
            includeTrackedChanges ? db.ChangeTracker.Entries<SapRoleWriteAttempt>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified).Select(entry => entry.Entity).ToArray() : [],
            includeTrackedChanges ? db.ChangeTracker.Entries<ExecutionQueueItemResource>()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .Select(entry => new TaskResourceRow(entry.Property(row => row.Id).CurrentValue,
                    entry.Property(row => row.ExecutionQueueItemId).CurrentValue,
                    entry.Entity.IsDeleted || entry.State == EntityState.Deleted, entry.Entity.ResourceKey)).ToArray() : [],
            cancellationToken, readContext: db, summaryOnly: summaryOnly);
    }

    private static async Task<IReadOnlyList<GovernedOperationWorkSnapshot>> ProjectAsync(
        IQueryable<ExecutionQueueItem> queueItems, IQueryable<AccessRemediationTask> accessTasks,
        IQueryable<SapRoleWriteAttempt> sapAttempts,
        IQueryable<ExecutionQueueItemResource> resources,
        IReadOnlyCollection<ExecutionQueueItem> tasks, IReadOnlyDictionary<long, Guid> entityPublicIds,
        IReadOnlyCollection<TrackedQueueRow> trackedQueue, IReadOnlyCollection<AccessRemediationTask> trackedAccess,
        IReadOnlyCollection<SapRoleWriteAttempt> trackedSap,
        IReadOnlyCollection<TaskResourceRow> trackedResources,
        CancellationToken cancellationToken,
        SataxisDbContext? readContext = null, bool summaryOnly = false)
    {
        if (tasks.Count == 0) return [];
        var predecessorIds = tasks
            .Where(item => item.PredecessorExecutionQueueItemId.HasValue)
            .Select(item => item.PredecessorExecutionQueueItemId!.Value)
            .Distinct()
            .ToArray();
        var predecessorPublicIds = predecessorIds.Length == 0
            ? new Dictionary<long, Guid>()
            : await (readContext is null ? queueItems.Where(item => predecessorIds.Contains(item.Id))
                : ExecutionQueueDependencyQuery.ReadCommittedForIds(readContext, predecessorIds).AsNoTracking().IgnoreQueryFilters())
                .ToDictionaryAsync(item => item.Id, item => item.PublicId, cancellationToken);
        var parentIds = tasks.Select(item => item.Id).ToArray();
        var childRows = new List<ChildTaskRow>();
        var knownRows = new HashSet<Guid>();
        var queriedParents = new HashSet<long>();
        var frontier = parentIds;
        while (true)
        {
            while (frontier.Length > 0)
            {
                queriedParents.UnionWith(frontier);
                // La consulta acotada ya filtra padres. Repetir Contains genera un segundo
                // OPENJSON y SQL puede volver a analizar toda la lista por cada padre.
                var descendantsQuery = readContext is null ? queueItems.Where(item => item.ParentExecutionQueueItemId.HasValue
                        && frontier.Contains(item.ParentExecutionQueueItemId.Value))
                    : ExecutionQueueDependencyQuery.ReadCommittedForParents(readContext, frontier).AsNoTracking().IgnoreQueryFilters();
                var descendants = await descendantsQuery.Where(item => !item.IsDeleted
                        && item.JobType != ExecutionQueueTypes.Notification)
                    .Select(item => new ChildTaskRow(item.Id, item.ParentExecutionQueueItemId!.Value,
                        item.PublicId, item.Status, item.EntityType, item.EntityId, item.FinishedAt, item.JobType, item.EntitySequence, false,
                        item.WaitingReasonCode == OperationalRecoveryMetadata.WaitingReasonCode, item.ResultJson, item.Attempts, item.MaxAttempts, item.ErrorMessage, item.PayloadJson, item.StartedAt, false))
                    .ToListAsync(cancellationToken);
                foreach (var tracked in trackedQueue.Where(item => item.ParentId.HasValue
                             && frontier.Contains(item.ParentId.Value)))
                {
                    var item = tracked.Item;
                    descendants.RemoveAll(row => row.PublicId == item.PublicId);
                    if (!item.IsDeleted && item.JobType != ExecutionQueueTypes.Notification) descendants.Add(new(tracked.Id, tracked.ParentId!.Value,
                        item.PublicId, item.Status, item.EntityType, item.EntityId, item.FinishedAt, item.JobType, item.EntitySequence, false,
                        item.WaitingReasonCode == OperationalRecoveryMetadata.WaitingReasonCode, item.ResultJson, item.Attempts, item.MaxAttempts, item.ErrorMessage, item.PayloadJson, item.StartedAt, false));
                }
                childRows.AddRange(descendants.Where(row => knownRows.Add(row.PublicId)));
                frontier = descendants.Select(row => row.Id).Where(id => !queriedParents.Contains(id)).Distinct().ToArray();
            }
            if (readContext is null) break;
            var knownIds = parentIds.Concat(childRows.Select(row => row.Id)).Distinct().ToArray();
            var retries = (await ExecutionQueueFollowUpScopeQuery.DetachedRetriesAsync(readContext, knownIds, cancellationToken, includeKnownRetries: true))
                .Where(row => !knownRows.Contains(row.Item.PublicId)).ToArray();
            if (retries.Length == 0) break;
            foreach (var retry in retries)
            {
                var item = retry.Item;
                if (knownRows.Add(item.PublicId)) childRows.Add(new(item.Id, retry.OriginId, item.PublicId, item.Status,
                    item.EntityType, item.EntityId, item.FinishedAt, item.JobType, item.EntitySequence, false,
                    item.WaitingReasonCode == OperationalRecoveryMetadata.WaitingReasonCode, item.ResultJson,
                    item.Attempts, item.MaxAttempts, item.ErrorMessage, item.PayloadJson, item.StartedAt, true));
            }
            frontier = retries.Select(row => row.Item.Id).Where(id => !queriedParents.Contains(id)).Distinct().ToArray();
        }
        var failedIds = childRows.Where(row => row.Status is (ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)).Select(row => row.Id)
            .Concat(tasks.Where(row => row.Status is (ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)).Select(row => row.Id)).Distinct().ToArray();
        var failedResources = readContext is null ? resources.Where(row => failedIds.Contains(row.ExecutionQueueItemId))
            : ExecutionQueueDependencyQuery.ResourcesReadCommittedForTasks(readContext, failedIds).AsNoTracking().IgnoreQueryFilters();
        var resourceRows = failedIds.Length == 0 ? [] : await failedResources
            .Select(row => new TaskResourceRow(row.Id, row.ExecutionQueueItemId, row.IsDeleted, row.ResourceKey)).ToListAsync(cancellationToken);
        foreach (var tracked in trackedResources.Where(row => failedIds.Contains(row.TaskId)))
        {
            resourceRows.RemoveAll(row => row.Id == tracked.Id);
            resourceRows.Add(tracked);
        }
        var reservedIds = resourceRows.Where(row => !row.IsDeleted).Select(row => row.TaskId).ToHashSet();
        var proofIds = reservedIds.Concat(childRows.Where(row => row.Attempts == 0 && row.StartedAt is null
                && row.Status is (ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)).Select(row => row.Id))
            .Concat(tasks.Where(row => row.Attempts == 0 && row.StartedAt is null
                && row.Status is (ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)).Select(row => row.Id)).Distinct().ToArray();
        var needsClosureProof = !summaryOnly || tasks.Any(item => HasRecordedAdministrativeClosure(item.ResultJson));
        var proofItems = !needsClosureProof || readContext is null || proofIds.Length == 0 ? []
            : await ExecutionQueueDependencyQuery.ReadCommittedForIds(readContext, proofIds).AsNoTracking().IgnoreQueryFilters().ToArrayAsync(cancellationToken);
        var proofById = proofItems.ToDictionary(row => row.Id);
        foreach (var tracked in trackedQueue.Where(row => proofIds.Contains(row.Id))) proofById[tracked.Id] = tracked.Item;
        var preDispatchEvidence = readContext is null || proofById.Count == 0
            ? new Dictionary<long, bool>()
            : await AccessPreDispatchEvidenceQuery.ForItemsAsync(readContext, proofById.Values.ToArray(), cancellationToken);
        childRows = childRows.Select(row => row with { ResolutionPending =
            !row.IsRecovered && GovernedOperationPresentation.RequiresResolution(row.JobType, row.Status, row.EntitySequence)
            || row.Status == ExecutionQueueStatuses.Failed && reservedIds.Contains(row.Id) }).ToList();
        var accessIds = childRows.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId.HasValue)
            .Select(row => row.EntityId!.Value)
            .Concat(tasks.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId.HasValue).Select(row => row.EntityId!.Value))
            .Distinct().ToArray();
        var accessRows = accessIds.Length == 0 ? [] : await accessTasks
            .Where(task => accessIds.Contains(task.Id))
            .Select(task => new AccessTaskRow(task.Id, task.Status, task.ExecutedAt, task.VerifiedAt, task.IsDeleted, false)
                { NotificationCycleId = task.NotificationCycleId, EffectiveOperationHash = task.EffectiveOperationHash,
                    RequiredApprovalCount = task.RequiredApprovalCount, ApprovalCount = task.ApprovalCount, ResultSummary = task.ResultSummary })
            .ToListAsync(cancellationToken);
        foreach (var tracked in trackedAccess.Where(task => accessIds.Contains(task.Id)))
        {
            accessRows.RemoveAll(row => row.Id == tracked.Id);
            accessRows.Add(new(tracked.Id, tracked.Status, tracked.ExecutedAt, tracked.VerifiedAt, tracked.IsDeleted, false)
                { NotificationCycleId = tracked.NotificationCycleId, EffectiveOperationHash = tracked.EffectiveOperationHash,
                    RequiredApprovalCount = tracked.RequiredApprovalCount, ApprovalCount = tracked.ApprovalCount, ResultSummary = tracked.ResultSummary });
        }
        var attempts = accessIds.Length == 0 ? [] : await sapAttempts.Where(attempt => accessIds.Contains(attempt.AccessRemediationTaskId))
            .Select(attempt => new SapAttemptRow(attempt.Id, attempt.AccessRemediationTaskId, attempt.ResolvedAt)).ToListAsync(cancellationToken);
        foreach (var tracked in trackedSap.Where(attempt => accessIds.Contains(attempt.AccessRemediationTaskId)))
        {
            attempts.RemoveAll(attempt => attempt.Id == tracked.Id);
            attempts.Add(new(tracked.Id, tracked.AccessRemediationTaskId, tracked.ResolvedAt));
        }
        var unresolved = attempts.Where(attempt => attempt.ResolvedAt is null).Select(attempt => attempt.TaskId).ToHashSet();
        accessRows = accessRows.Select(row => row with { UnresolvedWrite = unresolved.Contains(row.Id) }).ToList();
        var accessById = accessRows.ToDictionary(row => row.Id);
        var rowsByParent = childRows.ToLookup(row => row.ParentId);
        var childrenByParent = parentIds.ToDictionary(id => id,
            id => CurrentAttempts(Descendants(id, rowsByParent)));

        var snapshots = tasks.Select(item =>
            {
                var hasClosure = HasRecordedAdministrativeClosure(item.ResultJson);
                var summary = GovernedOperationSummaryFactory.Create(
                    item,
                    item.EntityId.HasValue ? entityPublicIds.GetValueOrDefault(item.EntityId.Value) : null,
                    item.PredecessorExecutionQueueItemId.HasValue
                        ? predecessorPublicIds.GetValueOrDefault(item.PredecessorExecutionQueueItemId.Value) : null,
                    ResolveWorkerDispatch(item),
                    ChildSummary(childrenByParent[item.Id], accessById),
                    childrenByParent[item.Id].Select(row => row.Status).ToArray(),
                    childrenByParent[item.Id].Any(row => row.ResolutionPending));
                var resultVersion = !summaryOnly || hasClosure ? ResultVersion(item, childrenByParent[item.Id], accessById) : "";
                var legacyClosureScope = !hasClosure ? null : AdministrativeClosureMetadata.Hash(resultVersion
                    + "|" + AdministrativeClosureMetadata.StateVersion(item) + "|"
                    + string.Join("|", childrenByParent[item.Id].OrderBy(row => row.PublicId).Select(row =>
                        $"{row.ParentId}:" + AdministrativeClosureMetadata.StateVersion(row.PublicId, row.Status,
                            row.Attempts, row.MaxAttempts, row.ResultJson, row.ErrorMessage, row.PayloadJson, row.FinishedAt))));
                var closureScope = !summaryOnly || hasClosure
                    ? ClosureScopeVersion(item, childrenByParent[item.Id], accessById, preDispatchEvidence, resourceRows) : "";
                var closure = !hasClosure ? null : AdministrativeClosureMetadata.Read(item.ResultJson, item.PublicId, closureScope, legacyClosureScope);
                if (closure is not null && summary.IsTerminal && summary.ChildSummary.Active == 0
                    && summary.ChildSummary.VerificationPending == 0)
                    summary = summary with { AdministrativeClosure = closure, PresentationState = "AdministrativelyClosed",
                        Summary = "Seguimiento cerrado administrativamente. Se conservan los fallos y la evidencia; no se repitieron accesos." };
                var currentOutcomes = childrenByParent[item.Id].Select(row =>
                    row.EntityType == nameof(AccessRemediationTask) && row.EntityId.HasValue
                        && accessById.TryGetValue(row.EntityId.Value, out var access)
                        ? access.IsDeleted || access.Status == AccessRemediationStatuses.Closed ? row.Status
                            : access.Status == AccessRemediationStatuses.Verified ? ExecutionQueueStatuses.Completed : access.Status
                        : row.Status).ToArray();
                return new GovernedOperationWorkSnapshot(item, summary, childrenByParent[item.Id].Length > 0,
                    resultVersion,
                    GovernedOperationSummaryFactory.FinalOutcome(summary, currentOutcomes))
                {
                    AdministrativeClosureScopeVersion = closureScope,
                    AdministrativeClosureBlockReason = summaryOnly ? ""
                        : ClosureBlockReason(item, childrenByParent[item.Id], resourceRows, accessById, preDispatchEvidence),
                    NotificationPending = GovernedOperationSummaryFactory.IsPendingStatus(item.Status)
                        || NotificationPending(childrenByParent[item.Id], accessById),
                    NotificationOutcome = GovernedOperationSummaryFactory.FinalOutcome(summary,
                        childrenByParent[item.Id].Select(row =>
                            row.EntityType == nameof(AccessRemediationTask) && row.EntityId.HasValue
                                && accessById.TryGetValue(row.EntityId.Value, out var access)
                                ? access.UnresolvedWrite || access.Status == AccessRemediationStatuses.Failed ? ExecutionQueueStatuses.Failed
                                    : access.Status == AccessRemediationStatuses.Verified ? ExecutionQueueStatuses.Completed
                                    : QueueOutcome(row.Status, row.ResultJson)
                                : QueueOutcome(row.Status, row.ResultJson))
                            .Append(QueueOutcome(item.Status, item.ResultJson)).ToArray())
                };
            })
            .ToArray();
        if (readContext is null) return snapshots;
        var operationApprovals = await GovernedOperationApprovalSummaryQuery.LoadAsync(readContext, tasks, cancellationToken);
        return snapshots.Select(snapshot => snapshot with
        {
            Summary = snapshot.Summary with { OperationApprovals = operationApprovals.GetValueOrDefault(snapshot.Task.Id) ?? [] }
        }).ToArray();
    }

    private static bool HasRecordedAdministrativeClosure(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(AdministrativeClosureMetadata.PropertyName, out var history)
                && history.ValueKind == JsonValueKind.Array && history.GetArrayLength() > 0;
        }
        catch (JsonException) { return false; }
    }

    private sealed record ChildTaskRow(long Id, long ParentId, Guid PublicId, string Status,
        string EntityType, long? EntityId, DateTimeOffset? FinishedAt, string JobType, long? EntitySequence,
        bool ResolutionPending, bool IsRecovered, string ResultJson, int Attempts, int MaxAttempts, string ErrorMessage, string PayloadJson, DateTimeOffset? StartedAt,
        bool IsDetachedRetry = false);
    private sealed record TaskResourceRow(long Id, long TaskId, bool IsDeleted, string ResourceKey);
    private sealed record TrackedQueueRow(ExecutionQueueItem Item, long Id, long? ParentId);
    private sealed record AccessTaskRow(long Id, string Status, DateTimeOffset? ExecutedAt, DateTimeOffset? VerifiedAt,
        bool IsDeleted, bool UnresolvedWrite)
    {
        public Guid NotificationCycleId { get; init; }
        public string EffectiveOperationHash { get; init; } = "";
        public int RequiredApprovalCount { get; init; }
        public int ApprovalCount { get; init; }
        public string ResultSummary { get; init; } = "";
    }
    private sealed record SapAttemptRow(long Id, long TaskId, DateTimeOffset? ResolvedAt);

    private sealed record ClosureWork(long Id, Guid PublicId, string Status, string JobType, long? EntitySequence,
        int Attempts, string ResultJson, string EntityType, long? EntityId);

    private static string ClosureBlockReason(ExecutionQueueItem item, IReadOnlyCollection<ChildTaskRow> children,
        IReadOnlyCollection<TaskResourceRow> resources, IReadOnlyDictionary<long, AccessTaskRow> accesses,
        IReadOnlyDictionary<long, bool> preDispatchEvidence)
    {
        var work = children.Select(row => new ClosureWork(row.Id, row.PublicId, row.Status, row.JobType, row.EntitySequence,
                row.Attempts, row.ResultJson, row.EntityType, row.EntityId))
            .Append(new(item.Id, item.PublicId, item.Status, item.JobType, item.EntitySequence,
                item.Attempts, item.ResultJson, item.EntityType, item.EntityId)).ToArray();
        var failed = work.Where(row => row.Status == ExecutionQueueStatuses.Failed).ToDictionary(row => row.Id);
        if (failed.Values.Any(row => (row.EntitySequence.HasValue || GovernedExecutionQueueJobTypes.Contains(row.JobType)
                    || row.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation)
                && !OperationalRecoveryMetadata.IsRecovered(row.ResultJson, row.PublicId)))
            return "Primero permita nuevos cambios sobre las propuestas fallidas.";
        if (resources.Any(row => !row.IsDeleted && failed.TryGetValue(row.TaskId, out var task)
                && !AdministrativeClosureReservationPolicy.CanRetain(task.JobType, task.ResultJson, row.ResourceKey,
                    preDispatchEvidence.TryGetValue(row.TaskId, out var confirmed) ? confirmed : null)))
            return AdministrativeClosureReservationPolicy.BlockReason;
        if (failed.Values.Any(row => ExecutionQueueOperationLabels.UsesAccessTask(row.JobType)
                && AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(row.Attempts, row.ResultJson)))
            return "Hay resultados externos inciertos. Resuelva su evidencia antes del cierre administrativo.";
        var access = work.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId.HasValue)
            .Select(row => row.EntityId!.Value).Distinct().Where(accesses.ContainsKey).Select(id => accesses[id]).ToArray();
        return access.Any(row => row.UnresolvedWrite || !row.IsDeleted && !IsTerminalAccess(row.Status))
            ? "Hay accesos pendientes de ejecución o verificación. Resuélvalos antes del cierre administrativo." : "";
    }

    // Una cancelación comprobada antes del primer intento reduce el trabajo pendiente.
    // No cambia lo revisado al cerrar. Todo otro cambio conserva su huella estricta.
    private static string ClosureScopeVersion(ExecutionQueueItem item, IReadOnlyCollection<ChildTaskRow> children,
        IReadOnlyDictionary<long, AccessTaskRow> accesses, IReadOnlyDictionary<long, bool> preDispatchEvidence,
        IReadOnlyCollection<TaskResourceRow> resources)
    {
        string State(long id, Guid publicId, long? parentId, string status, int attempts, int maxAttempts,
            string result, string error, string payload, DateTimeOffset? startedAt, DateTimeOffset? finishedAt,
            string entityType, long? entityId)
        {
            var access = entityType == nameof(AccessRemediationTask) ? accesses.GetValueOrDefault(entityId ?? 0) : null;
            var unstartedTerminal = attempts == 0 && startedAt is null
                && status is (ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)
                && access is { IsDeleted: false, UnresolvedWrite: false, ExecutedAt: null, VerifiedAt: null }
                && access.Status is (AccessRemediationStatuses.Failed or AccessRemediationStatuses.Cancelled)
                && !AccessRemediationExecutionPolicy.HasPossibleExternalMutation(0, access.ResultSummary)
                && preDispatchEvidence.GetValueOrDefault(id);
            return JsonSerializer.Serialize(new
            {
                parentId, entityType, entityId, startedAt,
                execution = AdministrativeClosureMetadata.StateVersion(publicId,
                    unstartedTerminal ? "TerminalSinEjecucion" : status, attempts, maxAttempts, result, error, payload,
                    unstartedTerminal ? null : finishedAt),
                task = access is null ? null : new
                {
                    status = unstartedTerminal ? "TerminalSinEjecucion" : access.Status,
                    access.ExecutedAt, access.VerifiedAt, access.IsDeleted, access.UnresolvedWrite,
                    access.NotificationCycleId, access.EffectiveOperationHash, access.RequiredApprovalCount, access.ApprovalCount,
                    result = AdministrativeClosureMetadata.Hash(access.ResultSummary),
                },
            });
        }

        var root = State(item.Id, item.PublicId, item.ParentExecutionQueueItemId, item.Status, item.Attempts, item.MaxAttempts,
            item.ResultJson, item.ErrorMessage, item.PayloadJson, item.StartedAt, item.FinishedAt, item.EntityType, item.EntityId);
        var descendants = children.OrderBy(row => row.PublicId).Select(row => State(row.Id, row.PublicId, row.ParentId,
            row.Status, row.Attempts, row.MaxAttempts, row.ResultJson, row.ErrorMessage, row.PayloadJson, row.StartedAt,
            row.FinishedAt, row.EntityType, row.EntityId));
        var workIds = children.Select(row => row.Id).Append(item.Id).ToHashSet();
        var reservations = resources.Where(row => workIds.Contains(row.TaskId)).OrderBy(row => row.Id);
        return "S2:" + AdministrativeClosureMetadata.Hash(JsonSerializer.Serialize(new { root, descendants, reservations }));
    }

    private static string ResultVersion(ExecutionQueueItem item, IReadOnlyCollection<ChildTaskRow> children,
        IReadOnlyDictionary<long, AccessTaskRow> accessById)
    {
        var value = new StringBuilder($"{item.PublicId:D}:{item.Status}:{item.FinishedAt?.UtcTicks}:{OperationalRecoveryMetadata.Read(item.ResultJson, item.PublicId)?.RecoveredAt.UtcTicks}");
        foreach (var child in children.OrderBy(row => row.PublicId))
        {
            value.Append($"|{child.PublicId:D}:{child.Status}:{child.FinishedAt?.UtcTicks}:{child.ResolutionPending}");
            if (child.EntityType == nameof(AccessRemediationTask) && child.EntityId.HasValue
                && accessById.TryGetValue(child.EntityId.Value, out var access))
            {
                value.Append($":{access.Status}:{access.ExecutedAt?.UtcTicks}:{access.VerifiedAt?.UtcTicks}:{access.IsDeleted}:{access.UnresolvedWrite}");
            }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToString())));
    }

    private static ChildTaskRow[] Descendants(long parentId, ILookup<long, ChildTaskRow> rowsByParent)
    {
        var result = new List<ChildTaskRow>();
        var visited = new HashSet<long> { parentId };
        var pending = new Queue<long>();
        pending.Enqueue(parentId);
        while (pending.TryDequeue(out var id))
        {
            foreach (var row in rowsByParent[id])
            {
                if (!visited.Add(row.Id)) throw new InvalidOperationException("La cadena de trabajos gobernados es circular.");
                result.Add(row);
                pending.Enqueue(row.Id);
            }
        }
        return result.ToArray();
    }

    private static ChildTaskRow[] CurrentAttempts(IReadOnlyCollection<ChildTaskRow> rows)
    {
        var supersededAttemptIds = rows
            .Where(row => row.IsDetachedRetry)
            .Select(row => row.ParentId)
            .ToHashSet();
        return rows.Where(row => !supersededAttemptIds.Contains(row.Id)).ToArray();
    }

    private sealed record NotificationResult(string? Status);
    private static readonly JsonSerializerOptions NotificationResultOptions = new() { PropertyNameCaseInsensitive = true };
    private static string QueueOutcome(string status, string json)
    {
        if (status != ExecutionQueueStatuses.Completed || string.IsNullOrWhiteSpace(json)) return status;
        try
        {
            return JsonSerializer.Deserialize<NotificationResult>(json, NotificationResultOptions)?.Status switch
            {
                "Failed" or "Error" => ExecutionQueueStatuses.Failed,
                "Cancelled" => ExecutionQueueStatuses.Cancelled,
                "Rejected" => ExecutionQueueStatuses.Rejected,
                _ => status
            };
        }
        catch (JsonException) { return ExecutionQueueStatuses.Failed; }
    }

    private static bool NotificationPending(IReadOnlyCollection<ChildTaskRow> rows,
        IReadOnlyDictionary<long, AccessTaskRow> accessById)
    {
        if (rows.Any(row => GovernedOperationSummaryFactory.IsPendingStatus(row.Status))) return true;
        return rows.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId.HasValue)
            .Select(row => row.EntityId!.Value).Distinct().Where(accessById.ContainsKey).Select(id => accessById[id])
            .Any(access => !access.IsDeleted && !IsTerminalAccess(access.Status)
                && !rows.Any(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId == access.Id
                    && row.Status is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected));
    }

    private static GovernedOperationChildSummaryDto ChildSummary(IReadOnlyCollection<ChildTaskRow> rows,
        IReadOnlyDictionary<long, AccessTaskRow> accessById)
    {
        var accessRows = rows.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId.HasValue)
            .Select(row => row.EntityId!.Value).Distinct().Where(accessById.ContainsKey).Select(id => accessById[id]).ToArray();
        var extraPending = accessRows.Count(access => ((!access.IsDeleted && !IsTerminalAccess(access.Status)) || RequiresVerification(access))
            && !rows.Any(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId == access.Id
                && GovernedOperationSummaryFactory.IsPendingStatus(row.Status)));
        bool AccessRejected(ChildTaskRow row) => row.EntityType == nameof(AccessRemediationTask) && row.EntityId.HasValue
            && accessById.TryGetValue(row.EntityId.Value, out var access) && access.Status == AccessRemediationStatuses.Rejected;
        var extraFailures = accessRows.Count(access => access.Status == AccessRemediationStatuses.Failed
            && !rows.Any(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId == access.Id
                && row.Status == ExecutionQueueStatuses.Failed));
        return new(rows.Count + extraPending + extraFailures,
            rows.Count(row => GovernedOperationSummaryFactory.IsPendingStatus(row.Status)) + extraPending,
            rows.Count(row => row.Status == ExecutionQueueStatuses.Failed && !AccessRejected(row)) + extraFailures,
            rows.Count(row => row.Status == ExecutionQueueStatuses.Completed),
            rows.Count(row => row.Status == ExecutionQueueStatuses.Cancelled && !AccessRejected(row)))
        {
            Rejected = rows.Count(row => row.Status == ExecutionQueueStatuses.Rejected || AccessRejected(row)),
            VerificationPending = accessRows.Count(RequiresVerification)
        };
    }

    private static bool IsTerminalAccess(string status) => status is AccessRemediationStatuses.Rejected
        or AccessRemediationStatuses.Verified or AccessRemediationStatuses.Failed
        or AccessRemediationStatuses.Cancelled or AccessRemediationStatuses.Closed;

    private static bool RequiresVerification(AccessTaskRow access) =>
        access.UnresolvedWrite
        || !access.IsDeleted && (access.Status is AccessRemediationStatuses.Executed or AccessRemediationStatuses.VerificationPending
            || access.Status is not (AccessRemediationStatuses.Verified or AccessRemediationStatuses.Closed)
                && access.ExecutedAt.HasValue && (!access.VerifiedAt.HasValue || access.VerifiedAt < access.ExecutedAt));

    private static WorkerDispatchDecisionDto? ResolveWorkerDispatch(ExecutionQueueItem item)
    {
        var persisted = WorkerDispatchMetadata.ReadFromResult(item.ResultJson);
        if (persisted is not null || item.Status != ExecutionQueueStatuses.Paused)
            return persisted;

        try
        {
            using var result = JsonDocument.Parse(item.ResultJson);
            var approvalCount = ReadNonNegativeInt(result.RootElement, "approvalCount");
            var requiredApprovalCount = ReadNonNegativeInt(result.RootElement, "requiredApprovalCount");
            if (approvalCount >= requiredApprovalCount || requiredApprovalCount == 0)
                return null;

            return new WorkerDispatchDecisionDto(
                WorkerDispatchGroups.AccessModelChange,
                string.Empty,
                WorkerDispatchStatuses.PendingApproval,
                "La tarea espera completar las aprobaciones requeridas.",
                string.Empty,
                approvalCount,
                requiredApprovalCount,
                null,
                false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int ReadNonNegativeInt(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return 0;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.TryGetInt32(out var value))
            {
                return Math.Max(0, value);
            }
        }
        return 0;
    }
}
