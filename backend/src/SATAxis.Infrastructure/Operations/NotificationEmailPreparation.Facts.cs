using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class NotificationEmailPreparation
{
    internal static async Task<bool> CanPrepareRecoveryAsync(SataxisDbContext db, NotificationOccurrence occurrence, CancellationToken ct)
    {
        if (occurrence.Kind != "ProcessResult" || !occurrence.ResourceId.HasValue) return false;
        var certificationChanged = db.ChangeTracker.Entries<CertificationCampaignRun>().Any(x => x.Entity.PublicId == occurrence.ResourceId
            && x.State == EntityState.Modified && x.Property(row => row.FinishedAt).IsModified && x.Entity.FinishedAt.HasValue
            && x.Entity.Status is CertificationCampaignRunStatuses.PendingVerification or CertificationCampaignRunStatuses.Verified);
        var reportChanged = db.ChangeTracker.Entries<ReportRun>().Any(x => x.Entity.PublicId == occurrence.ResourceId
            && x.State == EntityState.Modified && x.Property(row => row.CompletedAt).IsModified && x.Entity.CompletedAt.HasValue && x.Entity.Status == "Completed");
        if (!certificationChanged && !reportChanged) return false;
        var scope = (certificationChanged ? "certification-evaluation:" : "report:") + occurrence.ResourceId.Value.ToString("D");
        var previous = await db.Notifications.AsNoTracking().Where(x => x.EmailScopeKey == scope && (x.Status == "Sent" || x.MayHaveBeenDelivered)).ToListAsync(ct);
        return previous.Any(x => ReadContext(x).Variables.GetValueOrDefault("result") == "fallido");
    }
    internal static async Task FromOccurrenceAsync(SataxisDbContext db, NotificationOccurrence occurrence,
        IEnumerable<long> candidateUsers, CancellationToken ct)
    {
        if (NotificationPublicationScope.IsSuppressed) return;
        if (occurrence.Kind == "ApprovalPending" && occurrence.ApprovalWorkflowId is { } workflowId)
        {
            var workflow = db.ApprovalWorkflows.Local.FirstOrDefault(x => x.PublicId == workflowId)
                ?? await db.ApprovalWorkflows.SingleAsync(x => x.PublicId == workflowId, ct);
            var context = await WorkflowContextAsync(db, workflow, occurrence, ct);
            var values = new Dictionary<string, string>(context.Variables, StringComparer.OrdinalIgnoreCase)
            {
                ["message"] = "Esta solicitud necesita tu revisión antes de continuar.\n\n"
                    + (workflow.Levels[workflow.CurrentLevel - 1].DecisionMode == ApprovalDecisionModes.Any
                        ? "En este nivel basta la aprobación de uno de sus designados." : "Se requiere completar la cantidad de aprobaciones definida por la política para este nivel."),
                ["level"] = workflow.CurrentLevel.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["currentLevel"] = workflow.CurrentLevel.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["decisionMode"] = workflow.Levels[workflow.CurrentLevel - 1].DecisionMode == ApprovalDecisionModes.Any ? "Uno" : "Todos"
            };
            context = context with { EventKey = $"approval-requested:{workflow.PublicId:D}:{workflow.ReportCycleId:D}:{workflow.CurrentLevel}", Variables = values };
            foreach (var recipient in await RecipientsAsync(db, candidateUsers, [], "Aprobador del nivel activo", ct))
                await StageAsync(db, EmailNotificationTypes.ApprovalRequested, ApprovalScope(workflow), context, recipient, ct);
        }
        else if (occurrence.Kind == AccessRemediationReasonPending.NotificationKind)
        {
            var details = await NotificationContextQuery.ForOccurrenceAsync(db, occurrence, ct);
            var context = Context(occurrence, occurrence.EventKey, new Dictionary<string, string>
            {
                ["message"] = "Esta operación necesita un Motivo antes de continuar con su aprobación.\n\nIngresá a SATAxis para completar la justificación solicitada.",
                ["resource"] = details?.Resource ?? occurrence.Reference, ["operation"] = details?.Operation ?? "Operación de acceso",
                ["requester"] = details?.RequestedBy ?? "", ["operationReason"] = details?.RequestReason ?? "",
                ["changes"] = DescribeChanges(details)
            });
            context = context with { DetailPath = DetailPath(context) };
            foreach (var recipient in await RecipientsAsync(db, candidateUsers, [], "Actor habilitado para completar el Motivo", ct))
                await StageAsync(db, EmailNotificationTypes.OperationReasonRequested, occurrence.EventKey, context, recipient, ct);
        }
        else if (LogicalAccountRequirementNotice.IsNotice(occurrence) && occurrence.Kind == CatalogModelNotice.AttentionKind)
        {
            var incident = db.AccessDeviations.Local.FirstOrDefault(x => x.PublicId == occurrence.ResourceId)
                ?? await db.AccessDeviations.SingleOrDefaultAsync(x => x.PublicId == occurrence.ResourceId, ct);
            if (incident?.AssignedSysUserId is not { } assignee) return;
            var person = await db.Persons.Where(x => x.Id == incident.PersonId).Select(x => new { x.FirstName, x.LastName }).SingleOrDefaultAsync(ct);
            var application = await db.BusinessApplications.Where(x => x.Id == incident.BusinessApplicationId).Select(x => x.Name).SingleOrDefaultAsync(ct) ?? "Aplicación";
            var connector = await db.Connectors.Where(x => x.Id == incident.ConnectorId).Select(x => x.Name).SingleOrDefaultAsync(ct) ?? "Conector";
            var personName = person is null ? "Identidad" : person.FirstName + " " + person.LastName;
            var values = new Dictionary<string, string>
            {
                ["message"] = "El acceso de la operación de origen sigue pendiente porque necesita una Cuenta receptora.\n\n"
                    + "Ingresá a SATAxis para revisar las opciones disponibles y resolver el requisito asignado.",
                ["resource"] = application + " · " + personName, ["personName"] = personName,
                ["applicationName"] = application, ["connectorName"] = connector, ["requirementReason"] = occurrence.Summary
            };
            var context = Context(occurrence, occurrence.EventKey, values);
            context = context with { DetailPath = DetailPath(context) };
            foreach (var recipient in await RecipientsAsync(db, [assignee], [], "Responsable asignado al requisito de Cuenta", ct))
                await StageAsync(db, EmailNotificationTypes.LogicalAccountResolutionRequested,
                    $"logical-account:{occurrence.SourceId:D}", context, recipient, ct);
        }
        else if (occurrence.Kind == "ProcessResult")
        {
            if (occurrence.ResourceType == nameof(ReportRun) && occurrence.ResourceId.HasValue)
                await ReportResultAsync(db, occurrence, ct);
            else if (occurrence.ResourceType == nameof(CertificationCampaignRun) && occurrence.ResourceId.HasValue)
                await CertificationResultAsync(db, occurrence, ct);
            // Una limpieza derivada puede ser quien cierre una cancelación ya confirmada.
            if (occurrence.SourceType is "Model" or "Execution")
                await PrepareRequestOutcomeAsync(db, "Model", occurrence.SourceId, ct);
        }
    }

    internal static async Task CaptureCertificationRequesterAsync(SataxisDbContext db, CertificationCampaignRun run, CancellationToken ct)
    {
        if (db.Entry(run).State != EntityState.Added || run.RequestedBySysUserIdSnapshot.HasValue) return;
        if (NotificationExecutionScope.ExecutionId is { } executionId)
        {
            var item = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.PublicId == executionId)
                .Select(x => new { x.PayloadJson, x.RequestedBySysUserId }).SingleOrDefaultAsync(ct);
            if (item is null) return;
            using var document = JsonDocument.Parse(item.PayloadJson);
            if (document.RootElement.TryGetProperty("notifyRequester", out var notify) && notify.ValueKind == JsonValueKind.True)
                run.RequestedBySysUserIdSnapshot = item.RequestedBySysUserId;
        }
        else if (run.TriggerSource is "UI" or "API" or CertificationExecutionSources.ManualAdditional)
            run.RequestedBySysUserIdSnapshot = db.CurrentActorId;
    }

    private static async Task ReportResultAsync(SataxisDbContext db, NotificationOccurrence occurrence, CancellationToken ct)
    {
        var report = db.ReportRuns.Local.FirstOrDefault(x => x.PublicId == occurrence.ResourceId)
            ?? await db.ReportRuns.AsNoTracking().Where(x => x.PublicId == occurrence.ResourceId).Select(x => new ReportRun
            {
                Id = x.Id, PublicId = x.PublicId, RunNumber = x.RunNumber, Status = x.Status, CompletedAt = x.CompletedAt,
                ExportPurpose = x.ExportPurpose, Format = x.Format, ReportCode = x.ReportCode,
                ExportRequestedBySysUserPublicId = x.ExportRequestedBySysUserPublicId, ReportDefinitionId = x.ReportDefinitionId
            }).SingleOrDefaultAsync(ct);
        if (report is null || !ReportExportPurposes.SendsCompletionEmail(report.ExportPurpose)
            || !report.CompletedAt.HasValue || report.Status is not ("Completed" or "Failed" or "Cancelled")) return;
        IReadOnlyList<EmailRecipient> recipients;
        if (report.ExportPurpose == ReportExportPurposes.ScheduledReport)
        {
            var item = db.ExecutionQueueItems.Local.FirstOrDefault(x => x.PublicId == occurrence.SourceId)
                ?? await db.ExecutionQueueItems.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == occurrence.SourceId, ct);
            if (item?.JobType != ExecutionQueueTypes.ScheduledJob) return;
            var job = await db.ScheduledJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.EntityId, ct);
            if (job is null) return;
            var ids = await db.SysUsers.Where(x => job.NotificationRecipientUserIds.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct);
            recipients = await RecipientsAsync(db, ids, [], "Destinatario de la programación del Reporte", ct);
        }
        else
        {
            var ids = await db.SysUsers.Where(x => x.PublicId == report.ExportRequestedBySysUserPublicId).Select(x => x.Id).ToArrayAsync(ct);
            recipients = await RecipientsAsync(db, ids, [], "Solicitante de la exportación", ct);
        }
        var name = report.ReportDefinitionId.HasValue
            ? await db.ReportDefinitions.Where(x => x.Id == report.ReportDefinitionId).Select(x => x.Name).SingleOrDefaultAsync(ct) : null;
        name ??= report.ExportPurpose == ReportExportPurposes.CertificationPdf ? "PDF de Ejecución de Certificación" : report.ReportCode;
        var result = OutcomeLabel(report.Status);
        var type = report.ExportPurpose == ReportExportPurposes.CertificationPdf
            ? EmailNotificationTypes.CertificationPdfExportFinished : EmailNotificationTypes.ReportExportFinished;
        var scopeKey = $"report:{report.PublicId:D}";
        var priorFailure = report.Status == "Completed"
            ? (await db.Notifications.AsNoTracking().Where(x => x.EmailScopeKey == scopeKey && x.EmailType == type
                && (x.Status == "Sent" || x.MayHaveBeenDelivered)).ToListAsync(ct))
                .FirstOrDefault(x => ReadContext(x).Variables.GetValueOrDefault("result") == "fallido") : null;
        var message = report.Status == "Completed"
            ? "La exportación terminó correctamente.\n\nEl archivo está disponible en SATAxis para su consulta o descarga."
            : $"La exportación terminó con resultado {result}.\n\nNo hay un archivo completado disponible para descargar.";
        if (priorFailure is not null) message += "\n\nSe confirmó la recuperación de la exportación que había fallado y fue comunicada.";
        var context = Context(occurrence, $"report:{report.PublicId:D}:{report.Status}", new Dictionary<string, string>
        {
            ["message"] = message, ["resource"] = name, ["reportName"] = name, ["reportCode"] = report.ReportCode,
            ["runNumber"] = report.RunNumber, ["format"] = report.Format, ["result"] = result,
            ["exportPurpose"] = report.ExportPurpose switch
            {
                ReportExportPurposes.ScheduledReport => "Reporte programado",
                ReportExportPurposes.CertificationPdf => "PDF de Certificación",
                _ => "Reporte manual"
            },
            ["fileAvailability"] = report.Status == "Completed" ? "Archivo disponible en SATAxis" : "Sin archivo completado disponible"
        }) with { Reference = report.RunNumber, OccurredAt = report.CompletedAt.Value, RecoveryOfDeliveryId = priorFailure?.PublicId };
        if (priorFailure is not null) context = context with { OccurrenceId = null };
        context = context with { DetailPath = DetailPath(context) };
        foreach (var recipient in recipients) await StageAsync(db, type, scopeKey, context, recipient, ct);
    }

    private static async Task CertificationResultAsync(SataxisDbContext db, NotificationOccurrence occurrence, CancellationToken ct)
    {
        ExecutionQueueItem? execution = null;
        if (occurrence.SourceType == "Execution")
        {
            execution = db.ExecutionQueueItems.Local.FirstOrDefault(x => x.PublicId == occurrence.SourceId)
                ?? await db.ExecutionQueueItems.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == occurrence.SourceId, ct);
            if (execution is null || !(CertificationCampaignQueueJobTypes.IsEvaluation(execution.JobType)
                || execution.JobType == ExecutionQueueTypes.CertificationCampaign)) return;
        }
        else if (occurrence.SourceType != RegisteredRunNotice.Source || occurrence.SourceId != occurrence.ResourceId
            || occurrence.EventKey != $"{RegisteredRunNotice.Prefix}{occurrence.SourceId:D}:result") return;
        var run = db.CertificationCampaignRuns.Local.FirstOrDefault(x => x.PublicId == occurrence.ResourceId)
            ?? await db.CertificationCampaignRuns.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == occurrence.ResourceId, ct);
        if (run is null || !run.FinishedAt.HasValue || run.Status is CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused
            or CertificationCampaignRunStatuses.Queued) return;
        var campaign = await db.CertificationCampaigns.AsNoTracking().Where(x => x.Id == run.CertificationCampaignId)
            .Select(x => x.Name).SingleOrDefaultAsync(ct) ?? "Campaña de Certificación";
        var users = run.RequestedBySysUserIdSnapshot is { } requester ? new[] { requester } : [];
        var recipients = await RecipientsAsync(db, users,
            run.OwnerPersonIdSnapshot is { } owner ? [owner] : [], "Participante de la evaluación de Certificación", ct);
        var evaluationStatus = run.Status is CertificationCampaignRunStatuses.PendingVerification or CertificationCampaignRunStatuses.Verified
            ? "Completed" : run.Status;
        var result = evaluationStatus == "Completed"
            && (run.NotEvaluableCount > 0 || run.UnavailableEvidenceSourceCount > 0)
            ? "completado con advertencias" : OutcomeLabel(evaluationStatus);
        var summary = NotificationResultCounts.Evaluation(run);
        var scopeKey = $"certification-evaluation:{run.PublicId:D}";
        var priorFailure = evaluationStatus == "Completed" && run.NotEvaluableCount == 0
            && run.UnavailableEvidenceSourceCount == 0
            ? (await db.Notifications.AsNoTracking().Where(x => x.EmailScopeKey == scopeKey
                && x.EmailType == EmailNotificationTypes.CertificationEvaluationFinished && (x.Status == "Sent" || x.MayHaveBeenDelivered))
                .ToListAsync(ct)).FirstOrDefault(x => ReadContext(x).Variables.GetValueOrDefault("result") == "fallido") : null;
        var context = Context(occurrence, $"certification-evaluation:{run.PublicId:D}:{evaluationStatus}", new Dictionary<string, string>
        {
            ["message"] = "Terminó la evaluación de esta ejecución.\n\n"
                + (priorFailure is not null ? "Se confirmó la recuperación del alcance de evaluación que había fallado y fue comunicado.\n\n" : "")
                + "Las decisiones, la verificación humana y las remediaciones posteriores conservan sus procesos independientes.",
            ["resource"] = campaign, ["campaignName"] = campaign, ["runNumber"] = run.RunNumber,
            ["evaluationSummary"] = summary.Replace(". ", ".\n"), ["result"] = result,
            ["evaluatedCount"] = run.EvaluatedCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["compliantCount"] = run.CompliantCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["notEvaluableCount"] = run.NotEvaluableCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
        }) with { Reference = run.RunNumber, OccurredAt = run.FinishedAt.Value, RecoveryOfDeliveryId = priorFailure?.PublicId };
        if (priorFailure is not null) context = context with { OccurrenceId = null };
        context = context with { DetailPath = DetailPath(context) };
        foreach (var recipient in recipients)
        {
            var reasons = new List<string>();
            if (recipient.UserId == run.RequestedBySysUserIdSnapshot || recipient.PersonId.HasValue
                && await db.SysUsers.AnyAsync(x => x.Id == run.RequestedBySysUserIdSnapshot && x.PersonId == recipient.PersonId, ct)) reasons.Add("Solicitante de la evaluación");
            if (recipient.PersonId == run.OwnerPersonIdSnapshot) reasons.Add("Responsable de la ejecución de Certificación");
            await StageAsync(db, EmailNotificationTypes.CertificationEvaluationFinished, scopeKey,
                context, recipient with { Reason = string.Join("; ", reasons) }, ct);
        }
    }

    private static string OutcomeLabel(string status) => status switch
    {
        "Completed" => "completado", "CompletedWithWarnings" => "completado con advertencias",
        "Failed" => "fallido", "Cancelled" => "cancelado", _ => "finalizado con observaciones"
    };
}
