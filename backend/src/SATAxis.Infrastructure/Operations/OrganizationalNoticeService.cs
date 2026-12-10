using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Publica hechos de cada tramo. No cambia vigencias, gobierno ni acceso físico.</summary>
internal static partial class OrganizationalNoticeService
{
    internal static async Task CaptureAsync(SataxisDbContext db, ExecutionQueueItem task, string action,
        long assignmentId, DateTimeOffset effectiveAt, CancellationToken ct,
        long? previousAssignmentId = null, long? authorizingTaskId = null, long? movementId = null,
        bool automatic = false, DateTimeOffset? now = null, string? description = null, long? relatedRequestTaskId = null)
    {
        if (await OrganizationalNoticeMetadata.ReadAppliedAsync(db, task, ct) is not null) return;
        var assignment = db.PersonOrganizationalAssignments.Local.FirstOrDefault(row => row.Id == assignmentId)
            ?? await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == assignmentId, ct);
        var person = db.Persons.Local.FirstOrDefault(row => row.Id == assignment.PersonId)
            ?? await db.Persons.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == assignment.PersonId, ct);
        var previousPair = previousAssignmentId.HasValue
            ? await db.PersonOrganizationalAssignments.IgnoreQueryFilters().Where(row => row.Id == previousAssignmentId)
                .Select(row => (long?)row.OrganizationUnitPositionId).SingleAsync(ct) : null;
        var authorizingId = authorizingTaskId ?? task.ParentExecutionQueueItemId;
        var authority = authorizingId.HasValue ? await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [authorizingId.Value])
            .AsNoTracking().IgnoreQueryFilters().SingleAsync(ct) : null;
        ExecutionQueueItem? original = null;
        PersonOrganizationalMovement? movement = null;
        if (movementId.HasValue)
        {
            movement = db.PersonOrganizationalMovements.Local.FirstOrDefault(row => row.Id == movementId)
                ?? await db.PersonOrganizationalMovements.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == movementId, ct);
            var originalId = movement.PreparationQueueItemId;
            original = originalId == authority?.Id ? authority : await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [originalId])
                .AsNoTracking().IgnoreQueryFilters().SingleAsync(ct);
            previousPair ??= await db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                .Where(row => row.Id == movement.SourceAssignmentId).Select(row => (long?)row.OrganizationUnitPositionId).SingleAsync(ct);
        }
        var origin = action is "Close" or "Expire" or "CancelAssignment" or "CancelReturn" or "CancelClosure" or "SupersededReturn"
            ? assignment.OrganizationUnitPositionId : previousPair;
        long? destination = action is "CancelReturn" or "CancelClosure" or "SupersededReturn" ? previousPair
            : action == "Close" && movementId.HasValue ? previousPair
            : action is "Close" or "Expire" or "CancelAssignment" ? null : assignment.OrganizationUnitPositionId;
        if (action == "ExpiredMovement")
        {
            var proposal = OrganizationalNoticeMetadata.ReadProposal(task)
                ?? throw new InvalidOperationException("El traslado vencido no conserva su contexto de origen y destino.");
            origin = proposal.Origin?.PairId;
            destination = proposal.Destination?.PairId;
        }
        var requester = authority?.RequestedBySysUserId ?? task.RequestedBySysUserId ?? (automatic ? null : db.CurrentActorId);
        long? relatedRequester = null;
        if (relatedRequestTaskId.HasValue)
        {
            var related = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [relatedRequestTaskId.Value])
                .AsNoTracking().IgnoreQueryFilters().SingleAsync(ct);
            relatedRequester = related.RequestedBySysUserId ?? OrganizationalNoticeMetadata.Read(related)?.RequesterId;
        }
        if (requester is null && action == "Expire" || action == "CancelAssignment")
        {
            var previous = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, nameof(PersonOrganizationalAssignment), assignmentId)
                .IgnoreQueryFilters().AsNoTracking()
                .Where(row => row.Id != task.Id && row.EntityType == nameof(PersonOrganizationalAssignment)
                    && row.EntityId == assignmentId && row.PayloadJson.Contains("\"organizationalNotice\""))
                .OrderByDescending(row => row.Id).FirstOrDefaultAsync(ct);
            if (previous is not null)
            {
                var previousRequester = OrganizationalNoticeMetadata.Read(previous)?.RequesterId;
                if (action == "Expire") requester = previousRequester;
                else relatedRequester ??= previousRequester;
            }
        }
        if (authority is null && task.ParentExecutionQueueItemId is null) task.RequestedBySysUserId ??= requester;
        var restoration = action is "CancelReturn" or "CancelClosure";
        var restoredReturnAt = restoration && movement?.ReturnAssignmentId is { } returnId
            ? await db.PersonOrganizationalAssignments.AsNoTracking().Where(row => row.Id == returnId)
                .Select(row => (DateTimeOffset?)row.ValidFrom).SingleOrDefaultAsync(ct) : null;
        var context = new OrganizationalNoticeContext(1, action, person.Id, person.FullName, assignment.Id,
            await PositionAsync(db, origin, ct), await PositionAsync(db, destination, ct), effectiveAt, automatic,
            requester, original?.RequestedBySysUserId, authority?.PublicId, movementId, description, relatedRequester,
            restoredReturnAt, restoration ? assignment.ValidTo : null);
        await OrganizationalNoticeMetadata.WriteAppliedAsync(db, task, context, ct);
        if (person.CreationPending) return;
        if (effectiveAt > (now ?? DateTimeOffset.UtcNow) && !(action == "Return" && automatic))
            await PublishAsync(db, task, context, "scheduled", context.ScheduledTitle, "Information", now ?? DateTimeOffset.UtcNow, ct);
        else if (effectiveAt <= (now ?? DateTimeOffset.UtcNow))
            await PublishAsync(db, task, context, "effective", context.EffectiveTitle, "Information", effectiveAt, ct);
    }

    private static Task<OrganizationalNoticePosition?> PositionAsync(SataxisDbContext db, long? id, CancellationToken ct) =>
        db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking().Where(pair => pair.Id == id)
            .Select(pair => new OrganizationalNoticePosition(pair.Id, pair.OrganizationUnitId, pair.OrganizationUnit!.Name,
                pair.PositionId, pair.Position!.Name)).SingleOrDefaultAsync(ct);

    internal static async Task PublishChangesAsync(SataxisDbContext db, IEnumerable<ExecutionQueueItem> tasks, CancellationToken ct)
    {
        var changed = tasks.ToArray();
        var accountOrigins = await ReadAccountPreparationOriginsAsync(db, changed, ct);
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, changed.Concat(accountOrigins).ToArray(), ct);
        foreach (var task in ancestors.Values.Where(row => !row.IsDeleted).OrderBy(row => row.Id))
        {
            var context = OrganizationalNoticeMetadata.Read(task);
            if (context is null) continue;
            await PublishTaskAsync(db, task, context, DateTimeOffset.UtcNow, ct);
        }
    }

    // El coordinador existente llama a este descubrimiento al recuperar fechas debidas.
    internal static async Task DiscoverDueAsync(SataxisDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        long after = 0;
        while (true)
        {
            var queue = ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking();
            var active = new[] { ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Running,
                ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Paused };
            var activeIds = queue.Where(row => !row.IsDeleted && row.Id > after && row.AvailableAt <= now
                && row.JobType == ExecutionQueueTypes.AccessModelReconciliation && active.Contains(row.Status)).Select(row => row.Id);
            var trackedIds = from notice in db.NotificationOccurrences
                join row in queue on notice.SourceId equals row.PublicId
                where notice.Kind == OrganizationalNoticeContext.Kind && notice.SourceType == OrganizationalNoticeContext.SourceType
                    && row.Id > after && !row.IsDeleted && row.AvailableAt <= now
                    && row.JobType == ExecutionQueueTypes.AccessModelReconciliation
                    && !db.NotificationOccurrences.Any(result => result.SourceId == row.PublicId
                        && result.Kind == OrganizationalNoticeContext.Kind && result.EventKey.Contains(":result:"))
                select row.Id;
            var candidateIds = activeIds.Union(trackedIds);
            var tasks = await queue.Where(row => candidateIds.Contains(row.Id)
                && row.PayloadJson.Contains("\"organizationalNotice\"")
                && (row.Status != ExecutionQueueStatuses.Cancelled
                    || row.CancelRequestedAt >= row.AvailableAt && row.FinishedAt >= row.AvailableAt)
                && (!db.NotificationOccurrences.Any(notice => notice.SourceId == row.PublicId
                    && notice.Kind == OrganizationalNoticeContext.Kind && notice.EventKey.EndsWith(":effective"))
                    || row.FinishedAt.HasValue && !db.NotificationOccurrences.Any(notice => notice.SourceId == row.PublicId
                        && notice.Kind == OrganizationalNoticeContext.Kind && notice.EventKey.Contains(":result:"))))
                .OrderBy(row => row.Id).Take(100).ToListAsync(ct);
            if (tasks.Count == 0) break;
            foreach (var task in tasks)
                if (OrganizationalNoticeMetadata.Read(task) is { } context)
                    await PublishTaskAsync(db, task, context, now, ct);
            after = tasks[^1].Id;
        }
    }

    private static async Task PublishTaskAsync(SataxisDbContext db, ExecutionQueueItem task,
        OrganizationalNoticeContext context, DateTimeOffset now, CancellationToken ct)
    {
        if (context.EffectiveAt > now) return;
        if (!await db.Persons.AnyAsync(person => person.Id == context.PersonId && !person.CreationPending, ct)) return;
        var assignment = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == context.AssignmentId, ct);
        if ((assignment is null || assignment.IsDeleted) && !context.IsCancellation) return;
        if ((context.Action is "Close" or "Expire") && assignment?.ValidTo != context.EffectiveAt) return;
        if ((context.Action is "Assignment" or "Move" or "Return" or "Primary") && assignment?.ValidFrom != context.EffectiveAt) return;
        if (!context.IsCancellation && task.Status == ExecutionQueueStatuses.Cancelled
            && (task.CancelRequestedAt < context.EffectiveAt || task.FinishedAt < context.EffectiveAt)) return;
        await PublishAsync(db, task, context, "effective", context.EffectiveTitle, "Information", context.EffectiveAt, ct);
        if (context.Action is "SupersededReturn" or "ExpiredMovement") return;
        var attemptStartedAt = task.StartedAt ?? task.CreatedAt;
        // Un acceso compartido puede cambiar por el retorno u otra operación.
        // El éxito del intento ya cerrado del tramo conserva su historia.
        if (await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == OrganizationalNoticeContext.Kind
                && notice.SourceId == task.PublicId && notice.Severity == "Success" && notice.OccurredAt >= attemptStartedAt
                && notice.EventKey.Contains(":result:Completed:"), ct)) return;
        if (db.DeferOrganizationalResults)
        {
            db.DeferredOrganizationalResultTasks.Add(task.PublicId);
            return;
        }
        if (!task.FinishedAt.HasValue) return;
        var scope = await ReadBusinessScopeAsync(db, task, [context.PersonId], ct);
        if (scope.Pending || !await OperationFinalNotice.CanPublishAsync(db, task.PublicId, scope.Outcome, scope.Warnings, ct)) return;
        if (context.IsCancellation)
        {
            var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, [task.Id], true, ct);
            if (!snapshots.Any(row => row.HasChildren)) return;
        }
        var outcome = scope.Outcome;
        var warnings = scope.Warnings;
        var cycle = scope.Cycle;
        const string resultIdentity = "1";
        var severity = outcome == ExecutionQueueStatuses.Failed ? "Error"
            : outcome == ExecutionQueueStatuses.Completed && !warnings ? "Success" : "Warning";
        if (outcome == ExecutionQueueStatuses.Completed && await db.NotificationOccurrences.AnyAsync(notice =>
                notice.Kind == OrganizationalNoticeContext.Kind && notice.SourceId == task.PublicId
                && notice.OccurredAt >= attemptStartedAt && notice.Severity == severity
                && notice.EventKey.Contains(":result:Completed:"), ct)) return;
        await PublishAsync(db, task, context, "result:" + outcome + ":" + resultIdentity,
            NotificationEventTitles.Process(context.ReviewTitle, context.PersonName, false, outcome, warnings, partialCancellation: true),
            severity,
            now, ct, cycle, scope.AccessSummary, scope.Metrics, scope.Resolutions);
    }

    private static async Task PublishAsync(SataxisDbContext db, ExecutionQueueItem task, OrganizationalNoticeContext context,
        string code, string title, string severity, DateTimeOffset at, CancellationToken ct, string cycle = "", string accessSummary = "",
        IReadOnlyList<SATAxis.Application.Notifications.NotificationMetricGroupDto>? metrics = null,
        IReadOnlyList<SATAxis.Application.Notifications.NotificationAccessResolutionDto>? resolutions = null)
    {
        var key = $"org:{task.PublicId:D}:{code}";
        if (db.Database.CurrentTransaction is not null)
            await RegistrationSqlLock.AcquireAsync(db, "SATAxis.OrganizationalNotice:" + key, ct);
        if (db.NotificationOccurrences.Local.Any(row => row.EventKey == key)
            || await db.NotificationOccurrences.AnyAsync(row => row.EventKey == key, ct)) return;
        var recipients = await RecipientsAsync(db, context, ct);
        var positions = new[] { context.Origin, context.Destination }.OfType<OrganizationalNoticePosition>()
            .Select(row => $"{row.UnitName} / {row.PositionName}");
        var separator = context.Action is "Move" or "Return" or "Primary" ? " → " : "; ";
        var summary = $"{context.PersonName}. {string.Join(separator, positions)}. "
            + (context.Automatic ? "Automático." : "Manual.");
        if (context.Description is { Length: > 0 }) summary += " " + context.Description;
        if (code.StartsWith("result:", StringComparison.Ordinal))
            summary += " " + accessSummary;
        var notice = new NotificationOccurrence
        {
            ContextJson = NotificationResultMetricsStorage.Capture(null, metrics, resolutions),
            EventKey = key, Kind = OrganizationalNoticeContext.Kind, SourceType = OrganizationalNoticeContext.SourceType,
            SourceId = task.PublicId, ExecutionId = task.PublicId, OccurredAt = at, Title = title,
            Summary = summary, Severity = severity, Reference = context.PersonName,
            ResourceType = nameof(Person), ResourceId = null, PermissionModule = "access-change-tasks", AccessCycleKey = cycle
        };
        await new NotificationPublisher(db).PublishAsync(notice, recipients.Keys, "Evento organizativo", ct, recipients);
        if (code.StartsWith("result:", StringComparison.Ordinal)
            && (severity != "Warning" || OrganizationalNoticeMetadata.ResultOutcome(notice) != ExecutionQueueStatuses.Completed))
            await NotificationFollowUpPersistence.GovernedResultAsync(db, notice,
                OrganizationalNoticeMetadata.ResultOutcome(notice), ct);
    }

    internal static bool HasWarnings(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            var result = JsonSerializer.Deserialize<TechnicalResult>(json);
            return result?.WarningCount > 0 || result?.Status is "CompletedWithWarnings" or "Partial" or "PartiallyCompleted";
        }
        catch (JsonException)
        {
            // Un resultado ilegible no acredita éxito técnico sin advertencias.
            return true;
        }
    }

    internal static async Task<(long[] Ids, bool Warnings, string Summary, string[] Results, IReadOnlyList<SATAxis.Application.Notifications.NotificationMetricGroupDto> Metrics)> ReadScopeTasksAsync(SataxisDbContext db, long[] roots, CancellationToken ct)
    {
        var visited = roots.ToHashSet();
        var parents = roots;
        var warnings = false;
        var rows = new Dictionary<long, ScopeQueue>();
        while (parents.Length > 0)
        {
            var children = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                .Where(item => !item.IsDeleted && item.JobType != ExecutionQueueTypes.Notification && item.ParentExecutionQueueItemId.HasValue
                    && parents.Contains(item.ParentExecutionQueueItemId.Value))
                .Select(item => new ScopeQueue(item.Id, item.ResultJson, item.Status)).ToListAsync(ct);
            foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                         && entry.Entity.ParentExecutionQueueItemId.HasValue && parents.Contains(entry.Entity.ParentExecutionQueueItemId.Value)))
            {
                var id = entry.Property(item => item.Id).CurrentValue;
                children.RemoveAll(item => item.Id == id);
                if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted && entry.Entity.JobType != ExecutionQueueTypes.Notification) children.Add(new(id, entry.Entity.ResultJson, entry.Entity.Status));
            }
            foreach (var child in children) rows[child.Id] = child;
            warnings |= children.Any(item => HasWarnings(item.ResultJson));
            parents = children.Where(item => visited.Add(item.Id)).Select(item => item.Id).ToArray();
        }
        var summary = rows.Count == 0 ? "" : $"Trabajos derivados: {rows.Count}; completados: {rows.Values.Count(x => x.Status == ExecutionQueueStatuses.Completed)}; "
            + $"con errores: {rows.Values.Count(x => x.Status == ExecutionQueueStatuses.Failed)}; rechazados: {rows.Values.Count(x => x.Status == ExecutionQueueStatuses.Rejected)}; "
            + $"cancelados: {rows.Values.Count(x => x.Status == ExecutionQueueStatuses.Cancelled)}.";
        SATAxis.Application.Notifications.NotificationMetricGroupDto[] metrics = rows.Count == 0 ? [] : [new("Trabajos derivados", rows.Count,
            rows.Values.Count(row => row.Status == ExecutionQueueStatuses.Completed), rows.Values.Count(row => row.Status == ExecutionQueueStatuses.Failed),
            null, rows.Values.Count(row => row.Status == ExecutionQueueStatuses.Rejected), rows.Values.Count(row => row.Status == ExecutionQueueStatuses.Cancelled))];
        return (visited.ToArray(), warnings, summary, rows.Values.Select(row => row.ResultJson).ToArray(), metrics);
    }

    private sealed record ScopeQueue(long Id, string ResultJson, string Status);

    private sealed record TechnicalResult([property: JsonPropertyName("status")] string? Status = null,
        [property: JsonPropertyName("warningCount")] int WarningCount = 0);

    private static async Task<Dictionary<long, string>> RecipientsAsync(SataxisDbContext db, OrganizationalNoticeContext context, CancellationToken ct)
    {
        var result = new Dictionary<long, string>();
        void Add(long id, string reason) => result[id] = result.TryGetValue(id, out var previous) ? previous + "; " + reason : reason;
        if (context.RequesterId.HasValue) Add(context.RequesterId.Value, "Solicitante");
        if (context.OriginalRequesterId.HasValue && context.OriginalRequesterId != context.RequesterId)
            Add(context.OriginalRequesterId.Value, "Solicitante del traslado original");
        if (context.RelatedRequesterId.HasValue && context.RelatedRequesterId != context.RequesterId
            && context.RelatedRequesterId != context.OriginalRequesterId)
            Add(context.RelatedRequesterId.Value, "Solicitante de la programación cancelada");
        var publisher = new NotificationPublisher(db);
        foreach (var user in await publisher.UsersForPersonAsync(context.PersonId, ct)) Add(user, "Persona afectada");
        foreach (var endpoint in new[] { (context.Origin, "origen"), (context.Destination, "destino") })
        {
            if (endpoint.Item1 is not { } position) continue;
            var unitOwner = await db.OrganizationUnits.Where(row => row.Id == position.UnitId).Select(row => row.ResponsiblePersonId).SingleOrDefaultAsync(ct);
            var positionOwner = await db.Positions.Where(row => row.Id == position.PositionId).Select(row => row.ResponsiblePersonId).SingleOrDefaultAsync(ct);
            // Los nombres están congelados en el contexto del hecho. Las funciones caben
            // juntas en ReceiptReason (256), incluso cuando un usuario reúne todas ellas.
            foreach (var user in await publisher.UsersForPersonAsync(unitOwner, ct)) Add(user, $"Responsable de Unidad de {endpoint.Item2}");
            foreach (var user in await publisher.UsersForPersonAsync(positionOwner, ct)) Add(user, $"Responsable de Posición de {endpoint.Item2}");
        }
        return result;
    }
}
