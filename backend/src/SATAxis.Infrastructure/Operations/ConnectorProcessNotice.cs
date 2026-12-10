using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class ConnectorProcessNotice
{
    internal const string Source = "ConnectorProcess";
    private static string StartKey(Guid id, string cycle) => $"connectorprocess:{id:D}:started:{cycle}";
    internal static bool IsNotice(NotificationOccurrence notice) => notice.SourceType == Source
        && notice.ResourceType == nameof(Connector) && notice.ResourceId.HasValue
        && notice.Kind is "ProcessStarted" or "ProcessResult" or "ProcessControl" or "ConnectorFailure" or "ConnectorRecovery"
        && (notice.EventKey.StartsWith($"connectorprocess:{notice.SourceId:D}:", StringComparison.Ordinal)
            || notice.EventKey.StartsWith($"queue:{notice.SourceId:D}:", StringComparison.Ordinal));

    internal static async Task<bool> QueueAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (task.IsDeleted || task.ParentExecutionQueueItemId.HasValue && !IndependentProcessNotice.IsAuthorizedScheduledChild(task)) return false;
        var authorization = await IndependentProcessNotice.ReadAuthorizedScheduledParentAsync(db, task, ct);
        if (task.ParentExecutionQueueItemId.HasValue && authorization is null) return false;
        var requesterId = authorization?.RequestedBySysUserId ?? task.RequestedBySysUserId;
        var connectorId = await ConnectorIdAsync(db, task, ct);
        if (!connectorId.HasValue) return false;
        var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == connectorId, ct);
        var attempt = ProcessNoticeCycle.Key(task);
        var label = await FrozenLabelAsync(db, StartKey(task.PublicId, attempt), ct)
            ?? (task.Status == ExecutionQueueStatuses.Running ? Label(connector) : "Captura de datos del Conector");
        if (task.Status == ExecutionQueueStatuses.Running && task.StartedAt.HasValue)
            await PublishAsync(db, connector, task.PublicId, task.PublicId, StartKey(task.PublicId, attempt), "ProcessStarted",
                task.StartedAt.Value, SATAxis.Application.Notifications.NotificationEventTitles.Process(label, null, true),
                "El proceso comenzó. Todavía no acredita una captura completa ni cambios de acceso físico.",
                await RecipientsAsync(db, connector, requesterId, ct), ct);
        else if (task.FinishedAt.HasValue && task.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled)
        {
            var scope = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, task, [], ct);
            if (scope.Pending) return true;
            var recipients = await FrozenRecipientsAsync(db, StartKey(task.PublicId, attempt), ct)
                ?? await RecipientsAsync(db, connector, requesterId, ct);
            using var result = JsonDocument.Parse(string.IsNullOrWhiteSpace(task.ResultJson) ? "{}" : task.ResultJson);
            var businessStatus = result.RootElement.TryGetProperty("status", out var status)
                || result.RootElement.TryGetProperty("Status", out status) ? status.GetString() : "";
            var failed = scope.Outcome == ExecutionQueueStatuses.Failed || task.Status == ExecutionQueueStatuses.Failed || businessStatus is "Failed" or "Error";
            var cancelled = task.Status == ExecutionQueueStatuses.Cancelled || businessStatus == "Cancelled";
            var warnings = businessStatus is "CompletedWithWarnings" or "Partial" or "PartiallyCompleted"
                || (result.RootElement.TryGetProperty("warningCount", out var warning)
                    || result.RootElement.TryGetProperty("WarningCount", out warning)) && warning.TryGetInt32(out var count) && count > 0;
            if (!await OperationFinalNotice.CanPublishAsync(db, task.PublicId, failed ? "Failed" : cancelled ? "Cancelled" : "Completed", warnings, ct)) return true;
            var recovery = !failed && !cancelled && !warnings && !string.IsNullOrWhiteSpace(task.RecoveryOfFailureEventKey);
            if (failed || recovery)
                CatalogResponsibilityNotice.Merge(recipients, await new NotificationPublisher(db).TechnicalReceiptReasonsAsync(connector.Id, ct));
            var ending = cancelled ? "cancelada" : failed ? "finalizada con errores" : warnings ? "finalizada con advertencias" : recovery ? "recuperada" : "finalizada";
            await PublishAsync(db, connector, task.PublicId, task.PublicId, $"queue:{task.PublicId:D}:final:{(failed ? "Failed" : cancelled ? "Cancelled" : "Completed")}",
                failed ? "ConnectorFailure" : recovery ? "ConnectorRecovery" : "ProcessResult", task.FinishedAt.Value,
                SATAxis.Application.Notifications.NotificationEventTitles.Suffix(label, ": " + ending),
                recovery ? "El reintento de este trabajo terminó correctamente. Se conserva el aviso histórico del fallo."
                    : $"El proceso terminó: {ending}. Consultá su ejecución para ver la evidencia y el diagnóstico; este resultado no acredita cambios físicos de acceso.",
                recipients, ct, failed ? "Error" : cancelled || warnings ? "Warning" : "Success", scope.Metrics, scope.Resolutions);
        }
        return true;
    }

    private static async Task<long?> ConnectorIdAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        long? connectorId = task.JobType == ExecutionQueueTypes.ConnectorRead && task.EntityType == nameof(Connector) ? task.EntityId : null;
        if (task.JobType == ExecutionQueueTypes.ScheduledJob)
        {
            var scheduled = await db.ScheduledJobs.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.EntityId, ct);
            if (scheduled?.JobType != ExecutionQueueTypes.ConnectorRead) return null;
            using var parameters = JsonDocument.Parse(scheduled.ParametersJson);
            if (!parameters.RootElement.TryGetProperty("connectorId", out var value) || !value.TryGetGuid(out var publicId)) return null;
            connectorId = await db.Connectors.IgnoreQueryFilters().Where(x => x.PublicId == publicId).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        }
        return connectorId;
    }

    internal static async Task<bool> ControlAsync(SataxisDbContext db, ExecutionQueueItem task, NotificationOccurrence request, bool resume, CancellationToken ct)
    {
        if (task.IsDeleted || task.ParentExecutionQueueItemId.HasValue && !IndependentProcessNotice.IsAuthorizedScheduledChild(task)) return false;
        var authorization = await IndependentProcessNotice.ReadAuthorizedScheduledParentAsync(db, task, ct);
        if (task.ParentExecutionQueueItemId.HasValue && authorization is null) return false;
        var id = await ConnectorIdAsync(db, task, ct);
        if (!id.HasValue) return false;
        var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == id.Value, ct);
        var recipients = await FrozenRecipientsAsync(db, StartKey(task.PublicId, ProcessNoticeCycle.Key(task)), ct)
            ?? await RecipientsAsync(db, connector, authorization?.RequestedBySysUserId ?? task.RequestedBySysUserId, ct);
        var label = await FrozenLabelAsync(db, StartKey(task.PublicId, ProcessNoticeCycle.Key(task)), ct) ?? "Captura de datos del Conector";
        await PublishAsync(db, connector, task.PublicId, task.PublicId, $"connectorprocess:{task.PublicId:D}:control:{(resume ? "resume" : "pause")}:{request.SourceId:D}",
            "ProcessControl", DateTimeOffset.UtcNow, SATAxis.Application.Notifications.NotificationEventTitles.Control(label, null, resume, true),
            resume ? "Se retiró la pausa manual. Continuará según su programación; no comienza otro intento."
                : "Se confirmó la pausa manual. No revierte efectos ni acredita el final de la captura.", recipients, ct);
        return true;
    }

    internal static async Task StartRunAsync(SataxisDbContext db, Connector connector, ConnectorRun run, bool preview, CancellationToken ct)
    {
        if (NotificationExecutionScope.ExecutionId.HasValue) return;
        await PublishAsync(db, connector, run.PublicId, null, StartKey(run.PublicId, "1"), "ProcessStarted", run.StartedAt,
            SATAxis.Application.Notifications.NotificationEventTitles.Process(Label(connector, preview), null, true),
            preview ? "La prueba registrada comenzó. No modifica los accesos observados." : "La captura registrada comenzó. Todavía no acredita evidencia completa.",
            await RecipientsAsync(db, connector, db.CurrentActorId, ct), ct);
    }

    internal static async Task<bool> FinishRunAsync(SataxisDbContext db, ConnectorRun run, CancellationToken ct)
    {
        var recipients = await FrozenRecipientsAsync(db, StartKey(run.PublicId, "1"), ct);
        if (recipients is null) return false;
        if (!run.FinishedAt.HasValue || run.Status == ConnectorRunStatuses.Running) return true;
        var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == run.ConnectorId, ct);
        var failed = run.Status == ConnectorRunStatuses.Failed;
        if (failed) CatalogResponsibilityNotice.Merge(recipients, await new NotificationPublisher(db).TechnicalReceiptReasonsAsync(connector.Id, ct));
        var startKey = StartKey(run.PublicId, "1");
        var start = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == startKey)
            ?? await db.NotificationOccurrences.SingleAsync(x => x.EventKey == startKey, ct);
        var preview = start.Title.StartsWith("Prueba", StringComparison.Ordinal);
        var label = start.Title.EndsWith(": iniciada", StringComparison.Ordinal)
            ? start.Title[..^10] : preview ? "Prueba del Conector" : "Captura de datos del Conector";
        var ending = failed ? "finalizada con errores" : run.Status == ConnectorRunStatuses.Cancelled ? "cancelada"
            : run.Status == ConnectorRunStatuses.CompletedWithWarnings ? "finalizada con advertencias" : "finalizada";
        await PublishAsync(db, connector, run.PublicId, null, $"connectorprocess:{run.PublicId:D}:result", failed ? "ConnectorFailure" : "ProcessResult",
            run.FinishedAt.Value, SATAxis.Application.Notifications.NotificationEventTitles.Suffix(label, ": " + ending),
            $"El proceso registrado terminó: {ending}. Consultá la ejecución para ver su evidencia. Este resultado no acredita cambios físicos de acceso.",
            recipients, ct, failed ? "Error" : ending == "finalizada" ? "Success" : "Warning");
        return true;
    }

    private static string Label(Connector connector, bool preview = false)
        => SATAxis.Application.Notifications.NotificationEventTitles.Named(preview ? "Prueba del Conector" : "Captura de datos del Conector", connector.Name);

    private static async Task<string?> FrozenLabelAsync(SataxisDbContext db, string key, CancellationToken ct)
    {
        var title = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == key)?.Title
            ?? await db.NotificationOccurrences.Where(x => x.EventKey == key).Select(x => x.Title).SingleOrDefaultAsync(ct);
        return title?.EndsWith(": iniciada", StringComparison.Ordinal) == true ? title[..^10] : null;
    }

    internal static async Task<bool> OwnsQueueAsync(SataxisDbContext db, Guid executionId, CancellationToken ct)
        => db.NotificationOccurrences.Local.Any(x => x.SourceType == Source && x.ExecutionId == executionId && x.Kind == "ProcessStarted")
            || await db.NotificationOccurrences.AnyAsync(x => x.SourceType == Source && x.ExecutionId == executionId && x.Kind == "ProcessStarted", ct);

    private static async Task<Dictionary<long, string>?> FrozenRecipientsAsync(SataxisDbContext db, string key, CancellationToken ct)
    {
        var start = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == key)
            ?? await db.NotificationOccurrences.SingleOrDefaultAsync(x => x.EventKey == key, ct);
        if (start is null) return null;
        var copies = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == start.Id).ToArrayAsync(ct);
        return copies.Concat(db.UserNotifications.Local.Where(x => x.Occurrence == start)).DistinctBy(x => x.RecipientSysUserId)
            .ToDictionary(x => x.RecipientSysUserId, x => x.ReceiptReason);
    }

    private static async Task<Dictionary<long, string>> RecipientsAsync(SataxisDbContext db, Connector connector, long? requester, CancellationToken ct)
    {
        var recipients = await CatalogResponsibilityNotice.RecipientsAsync(db, null, await CatalogResponsibilityNotice.ReadAsync(db, connector, ct), ct);
        if (requester.HasValue) CatalogResponsibilityNotice.Merge(recipients, new() { [requester.Value] = "Solicitante del proceso del Conector" });
        return recipients;
    }

    private static Task PublishAsync(SataxisDbContext db, Connector connector, Guid sourceId, Guid? executionId, string key, string kind,
        DateTimeOffset at, string title, string summary, Dictionary<long, string> recipients, CancellationToken ct, string severity = "Information",
        IReadOnlyList<SATAxis.Application.Notifications.NotificationMetricGroupDto>? metrics = null,
        IReadOnlyList<SATAxis.Application.Notifications.NotificationAccessResolutionDto>? resolutions = null)
        => new NotificationPublisher(db).PublishAsync(new NotificationOccurrence { EventKey = key, Kind = kind, SourceType = Source,
            ContextJson = NotificationResultMetricsStorage.Capture(null, metrics, resolutions),
            SourceId = sourceId, ExecutionId = executionId, OccurredAt = at, Title = title, Summary = connector.Name + ". " + summary,
            Severity = severity, ResourceType = nameof(Connector), ResourceId = connector.PublicId, PermissionModule = "connectors", Reference = connector.Name },
            recipients.Keys, "Participante del proceso del Conector", ct, recipients);
}
