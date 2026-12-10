using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Certification;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Persistence;

internal static partial class NotificationPublicationPersistence
{
    private static async Task PublishProcessResultsAsync(SataxisDbContext db, NotificationPublisher publisher, CancellationToken ct)
    {
        foreach (var entry in db.ChangeTracker.Entries<ConnectorRun>().Where(x => x.State is EntityState.Added or EntityState.Modified).ToArray())
        {
            var run = entry.Entity;
            if (await ConnectorProcessNotice.FinishRunAsync(db, run, ct)) continue;
            // Una captura auxiliar pertenece al resultado de la operación que la ejecutó.
            if (NotificationExecutionScope.ExecutionId.HasValue) continue;
            if (run.IsDeleted || run.Status != ConnectorRunStatuses.Failed || !run.FinishedAt.HasValue
                || entry.State == EntityState.Modified && entry.Property(x => x.Status).OriginalValue == run.Status
                    && entry.Property(x => x.FinishedAt).OriginalValue == run.FinishedAt) continue;
            var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == run.ConnectorId, ct);
            if (connector is null) continue;
            var reasons = await publisher.TechnicalReceiptReasonsAsync(connector.Id, ct);
            var executionId = NotificationExecutionScope.ExecutionId;
            await publisher.PublishAsync(new NotificationOccurrence
            {
                EventKey = $"connectorrun:{run.PublicId:D}:failed", Kind = "ConnectorFailure", OccurredAt = run.FinishedAt.Value, ExecutionId = executionId,
                Title = SATAxis.Application.Notifications.NotificationEventTitles.Process(SATAxis.Application.Notifications.NotificationEventTitles.Named("Captura de datos del Conector", connector.Name), null, false, "Failed"), Summary = $"La captura {run.RunNumber} de {connector.Name} terminó con error. Consultá el origen para ver el diagnóstico vigente.",
                Severity = "Error", SourceType = executionId.HasValue ? "Execution" : "Connector", SourceId = executionId ?? connector.PublicId,
                ResourceType = nameof(Connector), ResourceId = connector.PublicId, PermissionModule = "connectors", Reference = run.RunNumber
            }, reasons.Keys, "Responsabilidad técnica", ct, reasons);
        }
        // El heartbeat y el progreso no cambian el resultado del negocio. No
        // leer sus orígenes mientras otra transacción registra consecuencias.
        var entries = db.ChangeTracker.Entries<ExecutionQueueItem>().Where(x => x.State == EntityState.Added
            || x.State == EntityState.Modified && (x.Property(item => item.Status).IsModified
                || x.Property(item => item.StartedAt).IsModified || x.Property(item => item.FinishedAt).IsModified
                || HasBusinessResultChange(x) || x.Property(item => item.IsDeleted).IsModified)).ToArray();
        var changedTasks = entries.Select(entry => entry.Entity).ToArray();
        var resultTasks = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, changedTasks, ct);
        // Las entidades agregadas todavía no tienen su Id interno definitivo y no
        // pueden formar parte del diccionario de ancestros. Conservan, no obstante,
        // un resultado de negocio que debe publicarse en la misma transacción.
        foreach (var item in resultTasks.Values.Concat(changedTasks)
                     .DistinctBy(item => item.PublicId)
                     .OrderBy(item => item.Id))
        {
            // Sustituir un reloj que nunca comenzó no es otra operación fallida.
            // Su cancelación conserva la cola y la evidencia; el cambio de negocio tiene su propio final.
            if (TemporalCatalogNotice.IsAuthorization(item) || TemporalCatalogNotice.IsUnstartedCancelledClock(item)
                || IndependentProcessNotice.IsAuthorization(item)) continue;
            if (await ConnectorProcessNotice.QueueAsync(db, item, ct)) continue;
            if (await IndependentProcessNotice.QueueAsync(db, item, ct)) continue;
            if (item.IsDeleted || !item.FinishedAt.HasValue || item.Status is not ("Completed" or "Failed" or "Cancelled")
                || item.JobType == ExecutionQueueTypes.Notification
                || item.ParentExecutionQueueItemId.HasValue) continue;
            if (await CatalogModelNotice.OwnsAppliedTaskAsync(db, item, ct)) continue;
            if (await CatalogRequestAttentionNotice.PublishAsync(db, item, ct)) continue;
            var hasOrganizationalStages = await OrganizationalNoticeMetadata.OwnsStagesAsync(db, item, ct);
            if (hasOrganizationalStages || await OrganizationalNoticeMetadata.ReadAppliedAsync(db, item, ct) is not null
                || await OrganizationalNoticeService.IsIncludedAccountPreparationAsync(db, item, ct))
            {
                await OrganizationalNoticeService.PublishStageRegistrationFailureAsync(db, item, ct);
                await OrganizationalNoticeService.PublishAppliedRecoveryAsync(db, item, ct);
                continue;
            }
            if (await OrganizationalNoticeService.PublishUnappliedFailureAsync(db, item, ct)) continue;
            if (GovernedExecutionQueueJobTypes.Contains(item.JobType))
            {
                if (await GovernedResultNoticeIdentity.WasCompletedAsync(db, item, ct)) continue;
                if (db.DeferOrganizationalResults)
                {
                    db.DeferredOrganizationalResultTasks.Add(item.PublicId);
                    continue;
                }
                // El cierre de la tarea principal no es el final de sus consecuencias.
                var scope = await GovernedOperationSummaryQuery.ForTasksAsync(db, [item.Id], true, ct);
                if (scope.Any(row => row.HasChildren)) continue;
            }
            var businessScope = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, item, [], ct);
            if (businessScope.Pending) continue;
            var recipients = new List<long>();
            var eventResource = await NotificationEventResources.CaptureAsync(db, item, ct);
            if (item.RequestedBySysUserId.HasValue) recipients.Add(item.RequestedBySysUserId.Value);
            var type = "Execution";
            var sourceId = item.PublicId;
            var resourceType = item.EntityType;
            Guid? resourceId = null;
            var module = "access-change-tasks";
            var kind = "ProcessResult";
            var reference = item.PublicId.ToString("D");
            var summary = item.ProgressMessage;
            using var result = ParseNotificationResult(item.ResultJson);
            var businessStatus = ResultText(result.RootElement, "status");
            var cancelled = item.Status == "Cancelled" || businessStatus == "Cancelled";
            var failed = !cancelled && (businessScope.Outcome == ExecutionQueueStatuses.Failed || item.Status == "Failed" || businessStatus is "Failed" or "Error");
            var warnings = !failed && !cancelled && (businessStatus is "CompletedWithWarnings" or "Partial" or "PartiallyCompleted"
                || ResultNumber(result.RootElement, "warningCount") > 0 || ResultNumber(result.RootElement, "unavailableEvidenceSourceCount") > 0);
            var resultSummary = ResultText(result.RootElement, "summary");
            if (!string.IsNullOrWhiteSpace(resultSummary)) summary = resultSummary;
            if (cancelled && !string.IsNullOrWhiteSpace(item.CancelReason))
                summary = string.Join(" ", new[] { summary, $"Motivo de cancelación: {item.CancelReason}" }
                    .Where(value => !string.IsNullOrWhiteSpace(value)));
            var receiptReasons = new Dictionary<long, string>();
            var connectorId = (long?)null;

            if (item.JobType == ExecutionQueueTypes.CertificationCampaign || CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)
                || item.JobType == CertificationCampaignQueueJobTypes.RemediateRun)
            {
                module = "certification-campaigns";
                var campaignId = item.EntityType == nameof(CertificationCampaignRun)
                    ? await db.CertificationCampaignRuns.IgnoreQueryFilters().Where(run => run.Id == item.EntityId).Select(run => (long?)run.CertificationCampaignId).SingleOrDefaultAsync(ct)
                    : item.EntityId;
                var campaign = await db.CertificationCampaigns.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == campaignId).Select(x => new { x.PublicId, x.Name, x.OwnerPersonId }).SingleOrDefaultAsync(ct);
                if (campaign is not null)
                {
                    resourceId = campaign.PublicId;
                    reference = campaign.Name;
                    resourceType = nameof(CertificationCampaign);
                    if (!item.RequestedBySysUserId.HasValue) recipients.AddRange(await publisher.UsersForPersonAsync(campaign.OwnerPersonId, ct));
                }
            }
            else if (item.JobType == ExecutionQueueTypes.ConnectorRead)
            {
                module = "connectors";
                connectorId = item.EntityId;
            }
            else if (item.JobType == ExecutionQueueTypes.ScheduledJob)
            {
                var job = await db.ScheduledJobs.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.EntityId, ct);
                module = "reports";
                if (job is not null)
                {
                    reference = job.Name;
                    if (job.JobType == ExecutionQueueTypes.ConnectorRead)
                    {
                        module = "connectors";
                        using var parameters = ParseNotificationResult(job.ParametersJson);
                        var publicConnector = Guid.TryParse(ResultText(parameters.RootElement, "connectorId"), out var parsedConnector) ? parsedConnector : Guid.Empty;
                        connectorId = await db.Connectors.IgnoreQueryFilters().Where(x => x.PublicId == publicConnector).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
                    }
                    else if (!item.RequestedBySysUserId.HasValue)
                        recipients.AddRange(await db.SysUsers.Where(x => x.IsActive && job.NotificationRecipientUserIds.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct));
                }
            }
            else if (item.JobType == ExecutionQueueTypes.ReportGeneration)
            {
                module = "reports";
            }
            else if (item.JobType is ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
            {
                var task = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.EntityId, ct);
                if (task is not null)
                {
                    type = "Access"; sourceId = task.PublicId; resourceType = nameof(AccessRemediationTask); resourceId = task.PublicId;
                    reference = task.TaskNumber;
                    recipients.Clear();
                    if (task.CreatedBySysUserId.HasValue) recipients.Add(task.CreatedBySysUserId.Value);
                }
            }
            else if (item.JobType == ExecutionQueueTypes.AccessRemediationObservation && item.RequestSource != "SapRoleRecovery")
            {
                var task = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.EntityId, ct);
                if (task is null || !task.ExecutedAt.HasValue) continue;
                var domainResult = db.ChangeTracker.Entries<AccessRemediationTask>().Any(entry =>
                    entry.Entity.Id == task.Id && entry.State == EntityState.Modified
                    && entry.Entity.VerifiedAt.HasValue && entry.Property(value => value.VerifiedAt).OriginalValue != entry.Entity.VerifiedAt
                    && entry.Property(value => value.ExecutedAt).OriginalValue.HasValue)
                    || task.VerifiedAt.HasValue && await db.NotificationOccurrences.AnyAsync(value => value.Kind == "AccessVerificationResult" && value.SourceId == task.PublicId
                        && value.OccurredAt >= item.CreatedAt, ct);
                if (domainResult) continue;
                type = "Access"; sourceId = task.PublicId; resourceType = nameof(AccessRemediationTask); resourceId = task.PublicId;
                kind = "AccessVerificationResult"; reference = task.TaskNumber;
                recipients.Clear(); if (task.CreatedBySysUserId.HasValue) recipients.Add(task.CreatedBySysUserId.Value);
                summary = "La verificación posterior confirmó su resultado. Consultá la solicitud para ver la evidencia vigente.";
            }

            if (connectorId.HasValue)
            {
                var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == connectorId)
                    .Select(x => new { x.PublicId, x.Name }).SingleOrDefaultAsync(ct);
                resourceType = nameof(Connector);
                resourceId = connector?.PublicId;
                reference = connector?.Name ?? reference;
                var recovery = item.Status == "Completed" && !failed && !warnings && !cancelled && !string.IsNullOrWhiteSpace(item.RecoveryOfFailureEventKey);
                var reasons = !item.RequestedBySysUserId.HasValue || failed || recovery
                    ? await publisher.TechnicalReceiptReasonsAsync(connectorId.Value, ct) : new Dictionary<long, string>();
                if (!item.RequestedBySysUserId.HasValue) recipients.AddRange(reasons.Keys);
                CatalogResponsibilityNotice.Merge(receiptReasons, reasons);
                recipients.AddRange(reasons.Keys);
                if (failed || recovery) kind = recovery ? "ConnectorRecovery" : "ConnectorFailure";
            }
            if (!await OperationFinalNotice.CanPublishAsync(db, item.PublicId, failed ? "Failed" : cancelled ? "Cancelled" : "Completed", warnings, ct)) continue;
            var outcome = cancelled ? "cancelado" : failed ? "finalizado con error" : warnings ? "finalizado con advertencias" : "finalizado";
            var context = await NotificationContextQuery.ForExecutionAsync(db, item, reference, ct);
            var titleResource = context.Resource;
            if (type == "Access")
            {
                var access = db.AccessRemediationTasks.Local.FirstOrDefault(value => value.PublicId == sourceId)
                    ?? await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(value => value.PublicId == sourceId, ct);
                if (access is not null)
                {
                    context = await NotificationContextQuery.ForAccessAsync(db, access, ct);
                    titleResource = NotificationContextQuery.AccessTitleResource(access);
                }
            }
            if (GovernedExecutionQueueJobTypes.Contains(item.JobType))
            {
                type = "Model";
            }
            if (Guid.TryParse(reference, out _) && context.Resource.Length > 0) reference = context.Resource[..Math.Min(context.Resource.Length, 512)];
            await publisher.PublishAsync(new NotificationOccurrence
            {
                EventKey = $"queue:{item.PublicId:D}:final:{(failed ? "Failed" : cancelled ? "Cancelled" : "Completed")}", Kind = kind, ExecutionId = item.PublicId,
                OccurredAt = item.FinishedAt.Value, Title = kind == "AccessVerificationResult"
                    ? SATAxis.Application.Notifications.NotificationEventTitles.AccessResult(true, failed ? "Error" : warnings || cancelled ? "Warning" : "Success", context.Operation, titleResource)
                    : GovernedExecutionQueueJobTypes.Contains(item.JobType)
                        ? SATAxis.Application.Notifications.NotificationEventTitles.Operation(context.Operation, context.Resource, cancelled ? "Cancelled" : failed ? "Failed" : "Completed", warnings)
                        : SATAxis.Application.Notifications.NotificationEventTitles.Reference("Resultado de " + SATAxis.Application.Notifications.NotificationEventTitles.Text(context.Operation, 220) + ": "
                            + (cancelled ? "cancelado" : failed ? "con errores" : warnings ? "con advertencias" : "completado"), context.Resource),
                Summary = NotificationContextQuery.Summary(context, string.IsNullOrWhiteSpace(summary) ? $"Resultado: {outcome}." : summary),
                Severity = failed ? "Error" : warnings || cancelled ? "Warning" : "Success",
                SourceType = type, SourceId = sourceId, ResourceType = eventResource?.ResourceType ?? resourceType,
                ResourceId = eventResource is not null ? eventResource.ResourceId : resourceId,
                PermissionModule = module, Reference = reference
            }, recipients, item.RequestedBySysUserId.HasValue ? "Solicitante o responsable técnico" : "Responsabilidad o destinatario configurado", ct, receiptReasons.Count > 0 ? receiptReasons : null);
        }

        foreach (var entry in db.ChangeTracker.Entries<AccessRemediationTask>().Where(x => x.State == EntityState.Modified).ToArray())
        {
            var task = entry.Entity;
            if (task.IsDeleted) continue;
            var separateVerification = task.VerifiedAt.HasValue && entry.Property(x => x.VerifiedAt).OriginalValue != task.VerifiedAt
                && entry.Property(x => x.ExecutedAt).OriginalValue.HasValue;
            var manualExecution = db.CurrentActorId.HasValue && !task.IsAutomatic && task.ExecutedAt.HasValue
                && entry.Property(x => x.ExecutedAt).OriginalValue != task.ExecutedAt;
            if (!separateVerification && !manualExecution) continue;
            if (await IndependentProcessNotice.AggregatesAccessAsync(db, task, ct)) continue;
            var date = separateVerification ? task.VerifiedAt!.Value : task.ExecutedAt!.Value;
            var result = task.ResultSummary.Length > 4000 ? task.ResultSummary[..4000] : task.ResultSummary;
            var context = await NotificationContextQuery.ForAccessAsync(db, task, ct);
            await publisher.PublishAsync(new NotificationOccurrence
            {
                EventKey = $"access:{task.PublicId:D}:{(separateVerification ? "verified" : "executed")}:{date.UtcTicks}",
                Kind = separateVerification ? "AccessVerificationResult" : "AccessExecutionResult", OccurredAt = date,
                Title = SATAxis.Application.Notifications.NotificationEventTitles.AccessResult(separateVerification,
                    task.Status == "Failed" ? "Error" : task.Status == "Verified" ? "Success" : "Information", context.Operation, NotificationContextQuery.AccessTitleResource(task)),
                Summary = NotificationContextQuery.Summary(context, string.IsNullOrWhiteSpace(result) ? "Podés consultar el resultado confirmado y su evidencia en la solicitud." : result),
                Severity = task.Status == "Failed" ? "Error" : task.Status == "Verified" ? "Success" : "Information",
                SourceType = "Access", SourceId = task.PublicId, ResourceType = nameof(AccessRemediationTask), ResourceId = task.PublicId,
                PermissionModule = "access-change-tasks", Reference = task.TaskNumber
            }, task.CreatedBySysUserId.HasValue ? [task.CreatedBySysUserId.Value] : [], "Solicitante", ct);
        }
    }

    private static bool HasBusinessResultChange(EntityEntry<ExecutionQueueItem> entry)
    {
        var result = entry.Property(item => item.ResultJson);
        if (!result.IsModified) return false;
        if (string.IsNullOrWhiteSpace(result.OriginalValue) || string.IsNullOrWhiteSpace(result.CurrentValue)) return true;
        try
        {
            if (JsonNode.Parse(result.OriginalValue) is not JsonObject before
                || JsonNode.Parse(result.CurrentValue) is not JsonObject after) return true;
            before.Remove("workerCheckpointToken");
            after.Remove("workerCheckpointToken");
            return !JsonNode.DeepEquals(before, after);
        }
        catch (JsonException) { return true; }
    }

    private static JsonDocument ParseNotificationResult(string json)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); }
        catch (JsonException) { return JsonDocument.Parse("{}"); }
    }
    private static string ResultText(JsonElement root, string name) => root.ValueKind == JsonValueKind.Object
        ? root.EnumerateObject().FirstOrDefault(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.String } value ? value.GetString() ?? "" : ""
        : "";
    private static int ResultNumber(JsonElement root, string name) => root.ValueKind == JsonValueKind.Object
        && root.EnumerateObject().FirstOrDefault(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.Number } value
        && value.TryGetInt32(out var number) ? number : 0;

}
