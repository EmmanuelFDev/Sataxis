using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Hitos de procesos reales; el trabajo de cola y su alcance conservan la autoridad.</summary>
internal static class IndependentProcessNotice
{
    internal const string Prefix = "independent-process:";
    internal static readonly string[] ResourceTypes = [nameof(CertificationCampaign), nameof(CertificationCampaignRun),
        nameof(SecurityMatrix), nameof(ReportRun), nameof(ScheduledJob), nameof(AccessDeviation), nameof(CertificationItem), nameof(AccessRemediationTask), nameof(ExecutionQueueItem)];
    private sealed record Target(string Label, string ResourceType, Guid ResourceId, string Reference, string Module,
        Dictionary<long, string> Recipients, string? TitleReference = null);

    internal static bool IsNotice(NotificationOccurrence notice) => notice.SourceType == "Execution"
        && notice.ResourceId.HasValue && ResourceTypes.Contains(notice.ResourceType, StringComparer.Ordinal)
        && notice.Kind is "ProcessStarted" or "ProcessResult" or "ProcessControl" or "ProcessAttention"
        && notice.EventKey.StartsWith(Prefix + notice.SourceId.ToString("D") + ":", StringComparison.Ordinal);

    internal static bool IsRunAuthorization(ExecutionQueueItem task) => task.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
        && task.EntityType is nameof(CertificationCampaign) or nameof(ScheduledJob)
        && task.OperationType == ExecutionOperationTypes.RunManually;
    internal static bool IsAuthorization(ExecutionQueueItem task) => IsRunAuthorization(task) && task.Status == ExecutionQueueStatuses.Completed;

    internal static bool IsAuthorizedScheduledChild(ExecutionQueueItem task) => task.ParentExecutionQueueItemId.HasValue
        && task.JobType == ExecutionQueueTypes.ScheduledJob && task.EntityType == nameof(ScheduledJob)
        && task.RequestSource == "SATAxis.EjecucionManualAutorizada";

    internal static async Task<ExecutionQueueItem?> ReadAuthorizedScheduledParentAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (!IsAuthorizedScheduledChild(task)) return null;
        var authorization = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [task.ParentExecutionQueueItemId!.Value])
            .AsNoTracking().SingleOrDefaultAsync(ct);
        return authorization is not null && !authorization.IsDeleted && authorization.EntityType == nameof(ScheduledJob)
            && authorization.EntityId == task.EntityId && IsRunAuthorization(authorization)
            && await db.AccessChangeEntitySnapshots.AnyAsync(x => x.ExecutionQueueItemId == authorization.Id && x.AppliedAt.HasValue, ct)
                ? authorization : null;
    }

    internal static bool IsQueue(ExecutionQueueItem task) => !task.IsDeleted
        && (!task.ParentExecutionQueueItemId.HasValue || IsAuthorizedScheduledChild(task))
        && (task.JobType == ExecutionQueueTypes.CertificationCampaign || CertificationCampaignQueueJobTypes.IsEvaluation(task.JobType)
            || task.JobType == CertificationCampaignQueueJobTypes.RemediateRun || task.JobType == ExecutionQueueTypes.ReportGeneration
            || task.JobType == ExecutionQueueTypes.ScheduledJob
            || task.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview
            || IsTestData(task)
            || task.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle && task.EntityType == nameof(SecurityMatrix)
                && task.OperationType == ExecutionOperationTypes.PublishVersion
            || task.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle && task.EntityType is nameof(AccessDeviation) or nameof(CertificationItem)
                && task.OperationType is ExecutionOperationTypes.Grant or ExecutionOperationTypes.Revoke
            || task.JobType is ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission or ExecutionQueueTypes.AccessRemediationObservation
                && task.EntityType == nameof(AccessRemediationTask));

    private static bool WaitsForAccess(ExecutionQueueItem task) => task.JobType is CertificationCampaignQueueJobTypes.RemediateRun or ExecutionQueueTypes.AccountRecipientRetentionReview
        || task.EntityType is nameof(AccessDeviation) or nameof(CertificationItem) or nameof(AccessRemediationTask);

    private static bool IsTestData(ExecutionQueueItem task) => task.EntityType == "TestDataScenario" && TestDataQueueJobTypes.All.Contains(task.JobType);

    internal static async Task<bool> ControlAsync(SataxisDbContext db, ExecutionQueueItem root, ExecutionQueueItem controlled,
        NotificationOccurrence request, bool resume, CancellationToken ct)
    {
        if (!IsQueue(root)) return false;
        if (controlled.Id != root.Id && await db.NotificationOccurrences.AnyAsync(x => x.SourceId == root.PublicId
            && x.Kind == "ProcessResult" && x.EventKey.StartsWith(Prefix) && x.EventKey.Contains(":Completed:"), ct)) return true;
        var target = await ResolveAsync(db, root, ct);
        if (target is null) return false;
        var recipients = await FrozenRecipientsAsync(db, $"{Prefix}{root.PublicId:D}:started:{ProcessNoticeCycle.Key(root)}", ct);
        if (recipients is not null) target = target with { Recipients = recipients };
        await PublishAsync(db, root, target, $"{Prefix}{root.PublicId:D}:control:{request.SourceId:D}:{(resume ? "resume" : "pause")}",
            "ProcessControl", DateTimeOffset.UtcNow, NotificationEventTitles.Control(target.Label, target.TitleReference ?? target.Reference,
                resume, !NotificationEventTitles.MasculineProcess(target.Label), controlled.Id != root.Id),
            resume ? "Se retiró la pausa manual. El proceso continuará según su programación y disponibilidad; no comienza otro intento."
                : "Se confirmó la pausa manual del trabajo. No revierte sus efectos ni acredita un resultado final.", ct);
        return true;
    }

    internal static async Task<bool> QueueAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        // Una página consultada no constituye una ejecución archivada ni un hito notificable.
        if (task.JobType == ExecutionQueueTypes.ReportGeneration && task.RequestSource == ReportViewContracts.RequestSource) return true;
        if (!IsQueue(task)) return false;
        // La agenda informa la cancelación de su trabajo futuro. La evidencia de cola se conserva,
        // pero una evaluación que nunca comenzó no necesita otro resultado independiente.
        if (CertificationWorkbenchCampaignQueueService.IsUnstartedAgendaCancellation(task)) return true;
        // Las capturas programadas ya tienen productor propio, con fallo/recuperación técnicos.
        if (task.JobType == ExecutionQueueTypes.ScheduledJob
            && await db.ScheduledJobs.IgnoreQueryFilters().AnyAsync(x => x.Id == task.EntityId && x.JobType == ExecutionQueueTypes.ConnectorRead, ct)) return false;
        if (task.EntityType == nameof(AccessRemediationTask) && task.EntityId.HasValue
            && await db.AccessRemediationTaskOrigins.AnyAsync(x => x.AccessRemediationTaskId == task.EntityId, ct)) return true;
        if (task.JobType == ExecutionQueueTypes.AccessRemediationObservation && task.EntityId.HasValue
            && await db.NotificationOccurrences.AnyAsync(start => start.ResourceType == nameof(AccessRemediationTask)
                && start.ResourceId == db.AccessRemediationTasks.Where(x => x.Id == task.EntityId).Select(x => x.PublicId).FirstOrDefault()
                && start.SourceId != task.PublicId && start.Kind == "ProcessStarted" && start.EventKey.StartsWith(Prefix)
                && !db.NotificationOccurrences.Any(result => result.SourceId == start.SourceId && result.Kind == "ProcessResult" && result.EventKey.StartsWith(Prefix)), ct)) return true;
        if (task.Id <= 0 || task.Status == ExecutionQueueStatuses.Rejected) return false;
        if (WaitsForAccess(task) && await db.NotificationOccurrences.AnyAsync(x => x.SourceId == task.PublicId
            && x.Kind == "ProcessResult" && x.EventKey.StartsWith(Prefix) && x.EventKey.Contains(":Completed:"), ct)) return true;
        var target = await ResolveAsync(db, task, ct);
        if (target is null) return false;
        var attempt = ProcessNoticeCycle.Key(task);
        var startKey = $"{Prefix}{task.PublicId:D}:started:{attempt}";
        if (task.Status == ExecutionQueueStatuses.Running && task.StartedAt.HasValue)
            await PublishAsync(db, task, target, startKey, "ProcessStarted", task.StartedAt.Value,
                NotificationEventTitles.Process(target.Label, target.TitleReference ?? target.Reference, true,
                    feminine: !NotificationEventTitles.MasculineProcess(target.Label)),
                "El proceso comenzó. Su resultado y la evidencia necesaria se informarán al cerrar esta solicitud.", ct);
        if (!task.FinishedAt.HasValue || task.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)) return true;
        if (db.DeferOrganizationalResults)
        {
            db.DeferredOrganizationalResultTasks.Add(task.PublicId);
            return true;
        }
        if (db.Database.CurrentTransaction is not null)
            await RegistrationSqlLock.AcquireAsync(db, "SATAxis.ProcessNotice:" + task.PublicId.ToString("D"), ct);
        var outcome = task.Status;
        var finishedAt = WaitsForAccess(task) ? DateTimeOffset.UtcNow : task.FinishedAt.Value;
        using var result = JsonDocument.Parse(string.IsNullOrWhiteSpace(task.ResultJson) ? "{}" : task.ResultJson);
        var businessStatus = Text(result.RootElement, "status");
        var warnings = businessStatus is "CompletedWithWarnings" or "Partial" or "PartiallyCompleted"
            || Number(result.RootElement, "warningCount") > 0 || Number(result.RootElement, "unavailableEvidenceSourceCount") > 0;
        if (businessStatus is "Failed" or "Error") outcome = ExecutionQueueStatuses.Failed;
        else if (businessStatus == "Cancelled") outcome = ExecutionQueueStatuses.Cancelled;
        var scope = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, task, [], ct);
        if (scope.Pending) return true;
        outcome = scope.Outcome;
        warnings |= scope.Warnings;
        AccessRemediationTask[] selected = [];
        var accessSummary = "";
        var evaluationSummary = "";
        if (WaitsForAccess(task))
        {
            accessSummary = scope.AccessSummary;
            selected = await SelectedBatchTasksAsync(db, task, ct);
            if (task.EntityType == nameof(AccessRemediationTask))
            {
                var access = db.AccessRemediationTasks.Local.FirstOrDefault(x => x.Id == task.EntityId)
                    ?? await db.AccessRemediationTasks.IgnoreQueryFilters().SingleAsync(x => x.Id == task.EntityId, ct);
                selected = [access];
            }
            var selectedIds = selected.Select(x => x.Id).ToArray();
            var jobs = selectedIds.Length == 0 ? [] : await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                .Where(x => !x.IsDeleted && x.JobType != ExecutionQueueTypes.Notification
                    && x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue && selectedIds.Contains(x.EntityId.Value)).ToListAsync(ct);
            foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(entry => entry.State is EntityState.Added or EntityState.Modified
                         && entry.Entity.EntityType == nameof(AccessRemediationTask) && entry.Entity.EntityId.HasValue
                         && selectedIds.Contains(entry.Entity.EntityId.Value)))
            {
                jobs.RemoveAll(x => x.PublicId == entry.Entity.PublicId);
                if (!entry.Entity.IsDeleted && entry.Entity.JobType != ExecutionQueueTypes.Notification) jobs.Add(entry.Entity);
            }
            var selectedRootIds = jobs.Where(x => x.Id > 0).Select(x => x.Id)
                .Concat(db.ChangeTracker.Entries<ExecutionQueueItem>().Where(entry => entry.State is EntityState.Added or EntityState.Modified
                        && !entry.Entity.IsDeleted && entry.Entity.EntityType == nameof(AccessRemediationTask)
                        && entry.Entity.EntityId.HasValue && selectedIds.Contains(entry.Entity.EntityId.Value))
                    .Select(entry => entry.Property(x => x.Id).CurrentValue)).Distinct().ToArray();
            var selectedSnapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, selectedRootIds, true, ct);
            if (selectedRootIds.Length > 0)
                scope = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, task, [], ct,
                    selectedRootIds.Append(task.Id).Distinct().ToArray());
            accessSummary = scope.AccessSummary;
            var terminalFailures = selectedSnapshots.Where(x => !x.NotificationPending
                    && x.NotificationOutcome is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
                .Select(x => x.Task.EntityId!.Value).ToHashSet();
            var failedAttempt = task.Status is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled;
            var pending = !failedAttempt && selected.Any(x => !Terminal(x) && !terminalFailures.Contains(x.Id));
            if (scope.Pending || pending)
            {
                return true;
            }
            outcome = scope.Outcome;
            if (selected.Any(x => x.Status == AccessRemediationStatuses.Failed)) outcome = ExecutionQueueStatuses.Failed;
            else if (selected.Any(x => x.Status == AccessRemediationStatuses.Rejected)) outcome = ExecutionQueueStatuses.Rejected;
            else if (selected.Any(x => x.Status == AccessRemediationStatuses.Cancelled)) outcome = ExecutionQueueStatuses.Cancelled;
            warnings |= scope.Warnings || selected.Any(x => x.IsDryRunOnly || x.Status == AccessRemediationStatuses.Closed);
        }
        else if (outcome == ExecutionQueueStatuses.Completed && target.ResourceType == nameof(ReportRun))
        {
            var report = db.ReportRuns.Local.FirstOrDefault(x => x.PublicId == target.ResourceId)
                ?? await ReportRunMetadataQuery.Select(db.ReportRuns.IgnoreQueryFilters().AsNoTracking()).SingleAsync(x => x.PublicId == target.ResourceId, ct);
            if (!report.CompletedAt.HasValue || report.Status is "Pending" or "Running") return true;
            if (report.CompletedAt.Value > finishedAt) finishedAt = report.CompletedAt.Value;
            if (report.Status == "Failed") outcome = ExecutionQueueStatuses.Failed;
            else if (report.Status == "Cancelled") outcome = ExecutionQueueStatuses.Cancelled;
        }
        else if (outcome == ExecutionQueueStatuses.Completed && task.JobType == ExecutionQueueTypes.ScheduledJob)
            return true; // Todavía no hay un documento exacto publicado por esta ejecución.
        else if (outcome == ExecutionQueueStatuses.Completed && (task.JobType == ExecutionQueueTypes.CertificationCampaign
            || CertificationCampaignQueueJobTypes.IsEvaluation(task.JobType)))
        {
            if (target.ResourceType != nameof(CertificationCampaignRun)) return true;
            var run = db.CertificationCampaignRuns.Local.FirstOrDefault(x => x.PublicId == target.ResourceId)
                ?? await db.CertificationCampaignRuns.IgnoreQueryFilters().SingleAsync(x => x.PublicId == target.ResourceId, ct);
            if (!run.FinishedAt.HasValue || run.Status is CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused) return true;
            if (run.Status == CertificationCampaignRunStatuses.Failed) outcome = ExecutionQueueStatuses.Failed;
            else if (run.Status == CertificationCampaignRunStatuses.Cancelled) outcome = ExecutionQueueStatuses.Cancelled;
            warnings |= run.UnavailableEvidenceSourceCount > 0 || run.NotEvaluableCount > 0;
            evaluationSummary = NotificationResultCounts.Evaluation(run);
        }
        else if (outcome == ExecutionQueueStatuses.Completed && task.EntityType == nameof(SecurityMatrix)
            && !await db.AccessChangeEntitySnapshots.AnyAsync(x => x.ExecutionQueueItemId == task.Id && x.AppliedAt.HasValue, ct)) return true;
        var recipients = await FrozenRecipientsAsync(db, startKey, ct);
        if (recipients is not null)
        {
            // Una publicación puede aplicar un relevo de responsable en su cabecera aprobada.
            if (task.EntityType == nameof(SecurityMatrix)) CatalogResponsibilityNotice.Merge(recipients, target.Recipients);
            target = target with { Recipients = recipients };
        }
        var ending = outcome == ExecutionQueueStatuses.Failed ? "finalizado con error"
            : outcome == ExecutionQueueStatuses.Rejected ? "rechazado" : outcome == ExecutionQueueStatuses.Cancelled ? "cancelado"
            : warnings ? "finalizado con advertencias" : "finalizado";
        if (!await OperationFinalNotice.CanPublishAsync(db, task.PublicId, outcome, warnings, ct)) return true;
        var key = $"{Prefix}{task.PublicId:D}:result:1:{outcome}:final";
        var summary = WaitsForAccess(task)
            ? "El alcance de esta solicitud terminó sin ejecución ni verificación pendientes. No acredita cambios fuera de sus destinos."
            : IsTestData(task) ? "Terminó la operación administrativa sobre este set. El resultado no acredita la observación ni la ejecución física de accesos en sus plataformas."
            : task.JobType == ExecutionQueueTypes.ReportGeneration || task.JobType == ExecutionQueueTypes.ScheduledJob
                ? "El resultado corresponde a esta generación. Un documento sólo está disponible si su ejecución publicó el artefacto correctamente."
                : task.EntityType == nameof(SecurityMatrix) ? "El resultado corresponde a la publicación de esta versión. No ejecuta accesos físicos."
                : "El resultado corresponde a esta evaluación y su evidencia. Las decisiones y remediaciones posteriores son operaciones independientes.";
        if (task.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview)
            summary = Text(result.RootElement, "message") + " Consultá los motivos por vínculo. Esta revisión no otorga ni revoca permisos físicos.";
        if (outcome != ExecutionQueueStatuses.Completed)
            summary = "La solicitud terminó " + ending + ". Consultá su evidencia; este aviso no acredita una aplicación ni un acceso físico correctos.";
        if (task.JobType == CertificationCampaignQueueJobTypes.RemediateRun)
            summary = BatchSummary(selected) + " " + summary;
        else if (WaitsForAccess(task))
            summary = (accessSummary.Length > 0 ? accessSummary : NotificationResultCounts.Access(selected)) + " " + summary;
        else if (evaluationSummary.Length > 0) summary = evaluationSummary + " " + summary;
        else if (IsTestData(task) && NotificationResultCounts.Administrative(result.RootElement) is { Length: > 0 } counts)
            summary = counts + " " + summary;
        await PublishAsync(db, task, target, key, "ProcessResult", finishedAt,
            NotificationEventTitles.Process(target.Label, target.TitleReference ?? target.Reference, false, outcome, warnings,
                !NotificationEventTitles.MasculineProcess(target.Label), outcome == ExecutionQueueStatuses.Cancelled && task.Status != ExecutionQueueStatuses.Cancelled), summary, ct,
            outcome == ExecutionQueueStatuses.Failed ? "Error" : outcome != ExecutionQueueStatuses.Completed || warnings ? "Warning" : "Success", scope.Metrics, scope.Resolutions);
        if (outcome == ExecutionQueueStatuses.Completed && !warnings)
        {
            var evidence = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == key)
                ?? await db.NotificationOccurrences.SingleAsync(x => x.EventKey == key, ct);
            await NotificationFollowUpPersistence.GovernedResultAsync(db, evidence, outcome, ct);
        }
        return true;
    }

    internal static async Task RefreshCertificationsAsync(SataxisDbContext db, CancellationToken ct)
    {
        var ids = db.ChangeTracker.Entries<CertificationCampaignRun>()
            .Where(x => x.State == EntityState.Modified && x.Entity.FinishedAt.HasValue
                && x.Entity.Status is not (CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused))
            .Select(x => x.Entity.Id).ToArray();
        if (ids.Length == 0) return;
        var details = await db.CertificationCampaignEvents.AsNoTracking()
            .Where(x => x.Stage == "EvaluationStarted" && x.CertificationCampaignRunId.HasValue && ids.Contains(x.CertificationCampaignRunId.Value))
            .Select(x => x.DetailsJson).ToArrayAsync(ct);
        var sources = details.Select(x => NotificationEventResources.ReadGuid(x, "executionQueueItemPublicId"))
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        if (sources.Length == 0) return;
        foreach (var task in await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                     .Where(x => sources.Contains(x.PublicId) && x.FinishedAt.HasValue && !x.IsDeleted).ToArrayAsync(ct))
            await QueueAsync(db, task, ct);
    }

    internal static async Task RefreshReportsAsync(SataxisDbContext db, CancellationToken ct)
    {
        var ids = db.ChangeTracker.Entries<ReportRun>().Where(x => x.State == EntityState.Modified && x.Entity.CompletedAt.HasValue)
            .Select(x => x.Entity.PublicId).ToArray();
        if (ids.Length == 0) return;
        var sources = await db.NotificationOccurrences.Where(x => x.SourceType == "Execution" && x.ResourceType == nameof(ReportRun)
            && x.ResourceId.HasValue && ids.Contains(x.ResourceId.Value) && x.EventKey.StartsWith(Prefix))
            .Select(x => x.SourceId).Distinct().ToArrayAsync(ct);
        foreach (var task in await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().Where(x => sources.Contains(x.PublicId)).ToArrayAsync(ct))
            await QueueAsync(db, task, ct);
    }

    internal static async Task<bool> AggregatesAccessAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
    {
        if (await db.NotificationOccurrences.AnyAsync(x => x.ResourceType == nameof(AccessRemediationTask) && x.ResourceId == task.PublicId
            && x.Kind == "ProcessStarted" && x.EventKey.StartsWith(Prefix), ct)) return true;
        var causeIds = await db.AccessRemediationTaskOrigins.Where(x => x.AccessRemediationTaskId == task.Id).Select(x => x.ExecutionQueueItemId).ToArrayAsync(ct);
        foreach (var root in await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, causeIds).AsNoTracking().ToArrayAsync(ct))
            if (IsQueue(root) && WaitsForAccess(root) || await FormalCatalogNotice.OwnsTaskAsync(db, root, ct)
                || await OrganizationalNoticeMetadata.OwnsStagesAsync(db, root, ct)
                || await CertificationExceptionBatchNotice.OwnsAsync(db, root, ct)) return true;
        var batches = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().Where(root => !root.IsDeleted
            && root.JobType == CertificationCampaignQueueJobTypes.RemediateRun && root.PayloadJson.Contains(task.PublicId.ToString("D"))
            && db.NotificationOccurrences.Any(start => start.SourceId == root.PublicId && start.Kind == "ProcessStarted" && start.EventKey.StartsWith(Prefix))
            && !db.NotificationOccurrences.Any(end => end.SourceId == root.PublicId && end.Kind == "ProcessResult"
                && end.EventKey.StartsWith(Prefix) && end.EventKey.Contains(":Completed:"))).ToArrayAsync(ct);
        if (batches.Any(x => BatchIds(x).Contains(task.PublicId))) return true;
        return false;
    }

    internal static async Task RefreshAsync(SataxisDbContext db, IEnumerable<ExecutionQueueItem> affected, CancellationToken ct)
    {
        var roots = (await GovernedOperationSummaryQuery.WithAncestorsAsync(db, affected.ToArray(), ct)).Values.ToDictionary(x => x.Id);
        var changedAccess = db.ChangeTracker.Entries<AccessRemediationTask>().Where(x => x.State == EntityState.Modified).Select(x => x.Entity).ToArray();
        foreach (var access in changedAccess)
        {
            foreach (var direct in await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                         .Where(x => !x.IsDeleted && x.EntityType == nameof(AccessRemediationTask) && x.EntityId == access.Id).ToArrayAsync(ct))
                if (IsQueue(direct)) roots.TryAdd(direct.Id, direct);
            foreach (var batch in await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                         .Where(x => !x.IsDeleted && x.JobType == CertificationCampaignQueueJobTypes.RemediateRun
                             && x.PayloadJson.Contains(access.PublicId.ToString("D"))).ToArrayAsync(ct))
                if (BatchIds(batch).Contains(access.PublicId)) roots.TryAdd(batch.Id, batch);
        }
        foreach (var root in roots.Values.Where(IsQueue).OrderBy(root => root.Id)) await QueueAsync(db, root, ct);
    }

    private static Guid[] BatchIds(ExecutionQueueItem task)
    {
        if (task.JobType != CertificationCampaignQueueJobTypes.RemediateRun) return [];
        using var json = JsonDocument.Parse(task.PayloadJson);
        return json.RootElement.TryGetProperty("taskIds", out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(x => x.GetGuid()).Distinct().ToArray() : [];
    }

    private static async Task<AccessRemediationTask[]> SelectedBatchTasksAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        var ids = BatchIds(task);
        if (ids.Length == 0) return [];
        var rows = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.PublicId)).ToArrayAsync(ct);
        if (rows.Length != ids.Length || rows.Any(x => x.IsDeleted))
            throw new InvalidOperationException("El lote de remediación no conserva todas sus tareas seleccionadas.");
        return rows.Select(x => db.AccessRemediationTasks.Local.FirstOrDefault(y => y.Id == x.Id) ?? x).ToArray();
    }

    private static bool Terminal(AccessRemediationTask task) => task.Status is AccessRemediationStatuses.Verified
        or AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Cancelled or AccessRemediationStatuses.Failed or AccessRemediationStatuses.Closed;

    private static string BatchSummary(AccessRemediationTask[] selected)
    {
        static string Outcome(IEnumerable<AccessRemediationTask> tasks)
        {
            if (tasks.Any(x => x.Status == AccessRemediationStatuses.Failed)) return "Failed";
            if (tasks.Any(x => x.Status == AccessRemediationStatuses.Rejected)) return "Rejected";
            if (tasks.Any(x => x.Status == AccessRemediationStatuses.Cancelled)) return "Cancelled";
            return tasks.All(x => x.Status == AccessRemediationStatuses.Verified && !x.IsDryRunOnly) ? "Verified" : "Warning";
        }
        static string Counts(string[] outcomes)
            => $"correctas: {outcomes.Count(x => x == "Verified")}; con errores: {outcomes.Count(x => x == "Failed")}; "
                + $"rechazadas: {outcomes.Count(x => x == "Rejected")}; canceladas: {outcomes.Count(x => x == "Cancelled")}; "
                + $"con advertencias: {outcomes.Count(x => x == "Warning")}";
        var accounts = selected.Where(x => x.AccountId.HasValue).GroupBy(x => x.AccountId).Select(Outcome).ToArray();
        var tasks = selected.Select(x => Outcome([x])).ToArray();
        return $"Cuentas: {accounts.Length}; {Counts(accounts)}. Tareas: {tasks.Length}; {Counts(tasks)}. "
            + $"Tareas sin Cuenta identificada: {selected.Count(x => !x.AccountId.HasValue)}.";
    }

    private static async Task<Target?> ResolveAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        var requesterId = task.RequestedBySysUserId;
        if (IsAuthorizedScheduledChild(task))
        {
            var authorization = await ReadAuthorizedScheduledParentAsync(db, task, ct);
            if (authorization is null) return null;
            requesterId = authorization.RequestedBySysUserId;
        }
        var recipients = requesterId.HasValue
            ? new Dictionary<long, string> { [requesterId.Value] = "Solicitante del proceso" } : [];
        if (task.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview)
            return new("Revisión de vínculos de Cuentas receptoras", nameof(ExecutionQueueItem), task.PublicId,
                task.PublicId.ToString("D"), "worker-operations", recipients, "");
        if (IsTestData(task))
        {
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var identifier = TestDataSetIdentifier.Normalize(Text(payload.RootElement, "setIdentifier"));
            var label = task.JobType switch
            {
                TestDataQueueJobTypes.Load => "Carga del set de prueba",
                TestDataQueueJobTypes.Activate => "Activación del set de prueba",
                TestDataQueueJobTypes.Deactivate => "Desactivación del set de prueba",
                _ => "Retiro del set de prueba"
            };
            return new(NotificationEventTitles.Named(label, identifier), nameof(ExecutionQueueItem), task.PublicId,
                identifier, "system-parameters", recipients, "");
        }
        if (task.JobType == ExecutionQueueTypes.CertificationCampaign || CertificationCampaignQueueJobTypes.IsEvaluation(task.JobType)
            || task.JobType == CertificationCampaignQueueJobTypes.RemediateRun)
        {
            var run = task.EntityType == nameof(CertificationCampaignRun)
                ? await db.CertificationCampaignRuns.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.EntityId, ct) : null;
            var id = run?.CertificationCampaignId ?? task.EntityId;
            var campaign = await db.CertificationCampaigns.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (campaign is null) return null;
            CatalogResponsibilityNotice.Merge(recipients, run?.OwnerPersonIdSnapshot is { } owner
                ? await CatalogResponsibilityNotice.ForPeopleAsync(db, [(owner, "Responsable de la ejecución de Certificación")], ct)
                : await CatalogResponsibilityNotice.RecipientsAsync(db, null, await CatalogResponsibilityNotice.ReadAsync(db, campaign, ct), ct));
            var resource = await NotificationEventResources.CaptureAsync(db, task, ct);
            return new(task.JobType == CertificationCampaignQueueJobTypes.RemediateRun ? "Remediación de Certificación"
                    : task.JobType == CertificationCampaignQueueJobTypes.RetryFailedSources ? "Reintento de fuentes de Certificación" : "Evaluación de Certificación",
                resource?.ResourceId.HasValue == true ? resource.ResourceType : nameof(CertificationCampaign), resource?.ResourceId ?? campaign.PublicId,
                run?.RunNumber ?? campaign.Name, "certification-campaigns", recipients);
        }
        if (task.EntityType == nameof(SecurityMatrix))
        {
            var matrix = await db.SecurityMatrices.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.EntityId, ct);
            if (matrix is null) return null;
            CatalogResponsibilityNotice.Merge(recipients, await CatalogResponsibilityNotice.RecipientsAsync(db, null, await CatalogResponsibilityNotice.ReadAsync(db, matrix, ct), ct));
            var name = await FrozenReferenceAsync(db, task, ct)
                ?? ChangeReferenceNames.Read(task.ChangeReferenceNamesJson).Find<SecurityMatrix>(matrix.Id)?.Name
                ?? (task.Status == ExecutionQueueStatuses.Running ? matrix.Name : "Matriz de Seguridad");
            return new("Publicación de Matriz", nameof(SecurityMatrix), matrix.PublicId, name, "security-matrices", recipients);
        }
        if (task.JobType == ExecutionQueueTypes.ScheduledJob)
        {
            var job = await db.ScheduledJobs.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.EntityId, ct);
            if (job is null || job.JobType == ExecutionQueueTypes.ConnectorRead) return null;
            foreach (var id in await db.SysUsers.Where(x => x.IsActive && job.NotificationRecipientUserIds.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct))
                CatalogResponsibilityNotice.Merge(recipients, new() { [id] = "Destinatario configurado del Proceso Programado" });
            var resource = await NotificationEventResources.CaptureAsync(db, task, ct);
            var name = await FrozenReferenceAsync(db, task, ct)
                ?? ChangeReferenceNames.Read(task.ChangeReferenceNamesJson).Find<ScheduledJob>(job.Id)?.Name
                ?? (task.Status == ExecutionQueueStatuses.Running ? job.Name : "Proceso Programado");
            return new(NotificationEventTitles.Named("Generación de reporte desde", name), resource?.ResourceId.HasValue == true ? resource.ResourceType : nameof(ScheduledJob),
                resource?.ResourceId ?? job.PublicId, name, "report-executions", recipients, "");
        }
        if (task.JobType == ExecutionQueueTypes.ReportGeneration)
        {
            var resource = await NotificationEventResources.CaptureAsync(db, task, ct);
            if (resource?.ResourceId is not { } id) return null;
            var report = await ReportRunMetadataQuery.Select(db.ReportRuns.IgnoreQueryFilters().AsNoTracking()).SingleOrDefaultAsync(x => x.PublicId == id, ct);
            return report is null ? null : new("Generación de reporte", nameof(ReportRun), id, report.RunNumber, "report-executions", recipients);
        }
        if (task.EntityType == nameof(AccessRemediationTask))
        {
            var access = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.EntityId, ct);
            if (access is null) return null;
            if (access.CreatedBySysUserId.HasValue) recipients.TryAdd(access.CreatedBySysUserId.Value, "Solicitante del cambio de acceso");
            if (access.ResponsibleSysUserId.HasValue) recipients.TryAdd(access.ResponsibleSysUserId.Value, "Responsable de gestionar el acceso");
            CatalogResponsibilityNotice.Merge(recipients, await DestinationRecipientsAsync(db, access.BusinessApplicationId, access.ConnectorId, ct));
            return new(task.JobType == ExecutionQueueTypes.AccessRemediationObservation ? "Verificación independiente de acceso" : NotificationEventTitles.AccessOperation(access.RemediationType),
                nameof(AccessRemediationTask), access.PublicId, access.TaskNumber, "access-change-tasks", recipients,
                NotificationContextQuery.AccessTitleResource(access));
        }
        if (task.EntityType == nameof(AccessDeviation))
        {
            var deviation = await db.AccessDeviations.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.EntityId, ct);
            if (deviation is null) return null;
            if (deviation.AssignedSysUserId.HasValue) recipients.TryAdd(deviation.AssignedSysUserId.Value, "Responsable del Desvío");
            CatalogResponsibilityNotice.Merge(recipients, await DestinationRecipientsAsync(db, deviation.BusinessApplicationId, deviation.ConnectorId, ct));
            return new("Remediación de Desvío de Acceso", nameof(AccessDeviation), deviation.PublicId, deviation.DeviationNumber, "access-deviations", recipients);
        }
        if (task.EntityType == nameof(CertificationItem))
        {
            var item = await db.CertificationItems.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.EntityId, ct);
            if (item is null) return null;
            var owner = await db.CertificationCampaignRuns.Where(x => x.Id == item.CertificationCampaignRunId).Select(x => x.OwnerPersonIdSnapshot).SingleAsync(ct);
            if (owner.HasValue) CatalogResponsibilityNotice.Merge(recipients,
                await CatalogResponsibilityNotice.ForPeopleAsync(db, [(owner.Value, "Responsable de la ejecución de Certificación")], ct));
            CatalogResponsibilityNotice.Merge(recipients, await AccessExceptionCatalogNotice.TargetRecipientsAsync(db, item.TechnicalRoleId, item.TechnicalPermissionId, ct));
            var runNumber = await db.CertificationCampaignRuns.IgnoreQueryFilters().Where(x => x.Id == item.CertificationCampaignRunId)
                .Select(x => x.RunNumber).SingleAsync(ct);
            return new("Remediación de Ítem de Certificación", nameof(CertificationItem), item.PublicId, "Ítem de Certificación", "certification-campaigns", recipients,
                $"ítem {item.SequenceNumber}, {runNumber}");
        }
        return null;
    }

    private static async Task<string?> FrozenReferenceAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        var key = $"{Prefix}{task.PublicId:D}:started:{ProcessNoticeCycle.Key(task)}";
        return db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == key)?.Reference
            ?? await db.NotificationOccurrences.Where(x => x.EventKey == key).Select(x => x.Reference).SingleOrDefaultAsync(ct);
    }

    internal static async Task<Dictionary<long, string>> DestinationRecipientsAsync(SataxisDbContext db, long? applicationId, long? connectorId, CancellationToken ct)
    {
        if (!applicationId.HasValue || !connectorId.HasValue) return [];
        var application = await db.BusinessApplications.IgnoreQueryFilters().Where(x => x.Id == applicationId).Select(x => x.PublicId).SingleAsync(ct);
        var connector = await db.Connectors.IgnoreQueryFilters().Where(x => x.Id == connectorId).Select(x => x.PublicId).SingleAsync(ct);
        return await TechnicalCatalogNotice.RecipientsAsync(db, [(application, connector)], ct);
    }

    private static async Task<Dictionary<long, string>?> FrozenRecipientsAsync(SataxisDbContext db, string key, CancellationToken ct)
    {
        var start = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == key)
            ?? await db.NotificationOccurrences.SingleOrDefaultAsync(x => x.EventKey == key, ct);
        if (start is null) return null;
        return (await db.UserNotifications.Where(x => x.NotificationOccurrenceId == start.Id).ToArrayAsync(ct))
            .Concat(db.UserNotifications.Local.Where(x => x.Occurrence == start)).DistinctBy(x => x.RecipientSysUserId)
            .ToDictionary(x => x.RecipientSysUserId, x => x.ReceiptReason);
    }

    private static Task PublishAsync(SataxisDbContext db, ExecutionQueueItem task, Target target, string key, string kind,
        DateTimeOffset at, string title, string summary, CancellationToken ct, string severity = "Information",
        IReadOnlyList<NotificationMetricGroupDto>? metrics = null,
        IReadOnlyList<NotificationAccessResolutionDto>? resolutions = null)
        => new NotificationPublisher(db).PublishAsync(new NotificationOccurrence { EventKey = key, SourceType = "Execution", SourceId = task.PublicId,
            ExecutionId = task.PublicId, Kind = kind, OccurredAt = at, Title = NotificationEventTitles.Text(title), Summary = target.Reference + ". " + summary,
            ContextJson = NotificationResultMetricsStorage.Capture(null, metrics, resolutions),
            Severity = severity, ResourceType = target.ResourceType, ResourceId = target.ResourceId, Reference = target.Reference[..Math.Min(target.Reference.Length, 512)],
            PermissionModule = target.Module }, target.Recipients.Keys, "Participante del proceso", ct, target.Recipients);

    private static string Text(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    private static int Number(JsonElement root, string name) => root.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : 0;
}
