using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Ejecuciones síncronas registradas y hechos del ítem; no inventa un trabajo de cola.</summary>
internal static class RegisteredRunNotice
{
    internal const string Source = "RegisteredRun";
    internal const string Prefix = "registered-run:";
    internal static bool IsNotice(NotificationOccurrence notice) => notice.SourceType == Source && notice.ResourceId.HasValue
        && notice.ResourceType is nameof(ReportRun) or nameof(CertificationCampaignRun)
        && notice.Kind is "ProcessStarted" or "ProcessResult"
        && notice.EventKey.StartsWith(Prefix + notice.SourceId.ToString("D") + ":", StringComparison.Ordinal);

    internal static Task PublishBatchAsync(SataxisDbContext db, Guid id, CertificationCampaignRun run, string phase, bool started,
        string title, string summary, Dictionary<long, string> recipients, CancellationToken ct, string severity = "Information")
        => PublishAsync(db, id, nameof(CertificationCampaignRun), run.PublicId, run.RunNumber, phase, started ? "ProcessStarted" : "ProcessResult",
            title, summary, "certification-campaigns", recipients, ct, severity);

    internal static async Task StartReportAsync(SataxisDbContext db, ReportRun run, CancellationToken ct)
    {
        if (NotificationExecutionScope.ExecutionId.HasValue || NotificationPublicationScope.IsSuppressed) return;
        var recipients = new Dictionary<long, string>();
        if (db.CurrentActorId.HasValue) recipients[db.CurrentActorId.Value] = "Solicitante del reporte";
        await PublishAsync(db, run.PublicId, nameof(ReportRun), run.PublicId, run.RunNumber, "started", "ProcessStarted",
            SATAxis.Application.Notifications.NotificationEventTitles.Process("Generación de reporte", run.RunNumber, true), "La generación registrada comenzó. El documento todavía no está disponible.", "report-executions", recipients, ct);
    }

    internal static Task FinishReportAsync(SataxisDbContext db, ReportRun run, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(db, async token =>
        {
            await PrepareReportResultAsync(db, run, token);
            await db.SaveChangesAsync(token);
        }, ct);

    internal static async Task PrepareReportResultsAsync(SataxisDbContext db, CancellationToken ct)
    {
        foreach (var entry in db.ChangeTracker.Entries<ReportRun>().Where(x => x.State == EntityState.Modified).ToArray())
            if (entry.Property(x => x.CompletedAt).IsModified || entry.Property(x => x.Status).IsModified)
                await PrepareReportResultAsync(db, entry.Entity, ct);
    }

    private static async Task PrepareReportResultAsync(SataxisDbContext db, ReportRun run, CancellationToken ct)
    {
            var recipients = await ReceiptsAsync(db, run.PublicId, ct);
            if (recipients is null || !run.CompletedAt.HasValue || run.Status is not ("Completed" or "Failed" or "Cancelled")) return;
            await PublishAsync(db, run.PublicId, nameof(ReportRun), run.PublicId, run.RunNumber, "result", "ProcessResult",
                SATAxis.Application.Notifications.NotificationEventTitles.Process("Generación de reporte", run.RunNumber, false, run.Status),
                run.Status == "Completed" ? "La generación terminó y conserva el documento de esta ejecución. Su apertura y descarga requieren permiso vigente."
                    : "La generación terminó sin un documento disponible. Consultá el origen para revisar su resultado.", "report-executions", recipients, ct,
                run.Status == "Completed" ? "Success" : run.Status == "Failed" ? "Error" : "Warning");
    }

    internal static async Task StartCertificationAsync(SataxisDbContext db, CertificationCampaignRun run, string name,
        bool queued, CancellationToken ct)
    {
        await NotificationEmailPreparation.CaptureCertificationRequesterAsync(db, run, ct);
        if (queued || NotificationExecutionScope.ExecutionId.HasValue || NotificationPublicationScope.IsSuppressed) return;
        var recipients = await CertificationRecipientsAsync(db, run, ct);
        await PublishAsync(db, run.PublicId, nameof(CertificationCampaignRun), run.PublicId, run.RunNumber, "started", "ProcessStarted",
            SATAxis.Application.Notifications.NotificationEventTitles.Process("Evaluación de Certificación", run.RunNumber, true), name + ". La evaluación comenzó. No acredita evidencia completa ni remediaciones.",
            "certification-campaigns", recipients, ct);
    }

    internal static async Task FinishCertificationsAsync(SataxisDbContext db, CancellationToken ct)
    {
        foreach (var entry in db.ChangeTracker.Entries<CertificationCampaignRun>().Where(x => x.State == EntityState.Modified).ToArray())
        {
            var run = entry.Entity;
            if (run.IsDeleted) continue;
            if (run.FinishedAt.HasValue && run.Status is not (CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused))
            {
                var recipients = await ReceiptsAsync(db, run.PublicId, ct);
                if (recipients is not null)
                {
                    var failed = run.Status == CertificationCampaignRunStatuses.Failed;
                    var cancelled = run.Status == CertificationCampaignRunStatuses.Cancelled;
                    var warnings = run.UnavailableEvidenceSourceCount > 0 || run.NotEvaluableCount > 0;
                    await PublishAsync(db, run.PublicId, nameof(CertificationCampaignRun), run.PublicId, run.RunNumber, "result", "ProcessResult",
                        SATAxis.Application.Notifications.NotificationEventTitles.Process("Evaluación de Certificación", run.RunNumber, false,
                            failed ? "Failed" : cancelled ? "Cancelled" : "Completed", warnings),
                        NotificationResultCounts.Evaluation(run) + " " + (failed || cancelled ? "La evaluación terminó sin acreditar evidencia completa. Consultá la ejecución para revisar las fuentes y los resultados disponibles."
                            : "La evaluación terminó con su evidencia disponible. Las decisiones y remediaciones posteriores conservan procesos independientes."),
                        "certification-campaigns", recipients, ct, failed ? "Error" : cancelled || warnings ? "Warning" : "Success");
                }
            }
            if (run.VerifiedAt.HasValue && entry.Property(x => x.VerifiedAt).OriginalValue != run.VerifiedAt)
                await PublishAsync(db, run.PublicId, nameof(CertificationCampaignRun), run.PublicId, run.RunNumber,
                    "verified:" + run.VerifiedAt.Value.UtcTicks, "ProcessResult", SATAxis.Application.Notifications.NotificationEventTitles.Reference("Verificación humana de Certificación registrada", run.RunNumber),
                    "Se registró la verificación humana de esta ejecución. No ejecuta por sí misma cambios de acceso.", "certification-campaigns",
                    await CertificationRecipientsAsync(db, run, ct), ct);
        }
    }

    internal static async Task AnnotationAsync(SataxisDbContext db, CertificationItem item, CertificationItemAnnotation annotation, CancellationToken ct)
    {
        var run = await db.CertificationCampaignRuns.IgnoreQueryFilters().SingleAsync(x => x.Id == item.CertificationCampaignRunId, ct);
        await PublishAsync(db, item.PublicId, nameof(CertificationCampaignRun), run.PublicId, run.RunNumber,
            "annotation:" + annotation.AnnotationNumber, "ProcessResult", SATAxis.Application.Notifications.NotificationEventTitles.Reference("Anotación de Certificación registrada", $"ítem {item.SequenceNumber}, {run.RunNumber}"),
            "Se guardó una anotación en un ítem de esta ejecución. El comentario y los adjuntos conservan sus permisos; no se certificó ni remedió el acceso.",
            "certification-campaigns", await CertificationRecipientsAsync(db, run, ct), ct);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<Dictionary<long, string>> CertificationRecipientsAsync(SataxisDbContext db, CertificationCampaignRun run, CancellationToken ct)
    {
        var result = await CatalogResponsibilityNotice.ForPeopleAsync(db,
            run.OwnerPersonIdSnapshot.HasValue ? [(run.OwnerPersonIdSnapshot.Value, "Responsable de la ejecución de Certificación")] : [], ct);
        if (db.CurrentActorId.HasValue) CatalogResponsibilityNotice.Merge(result, new() { [db.CurrentActorId.Value] = "Solicitante de la operación de Certificación" });
        return result;
    }

    private static async Task<Dictionary<long, string>?> ReceiptsAsync(SataxisDbContext db, Guid sourceId, CancellationToken ct)
    {
        var key = $"{Prefix}{sourceId:D}:started";
        var start = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == key)
            ?? await db.NotificationOccurrences.SingleOrDefaultAsync(x => x.EventKey == key, ct);
        if (start is null) return null;
        return (await db.UserNotifications.Where(x => x.NotificationOccurrenceId == start.Id).ToArrayAsync(ct))
            .Concat(db.UserNotifications.Local.Where(x => x.Occurrence == start)).DistinctBy(x => x.RecipientSysUserId)
            .ToDictionary(x => x.RecipientSysUserId, x => x.ReceiptReason);
    }

    private static Task PublishAsync(SataxisDbContext db, Guid sourceId, string type, Guid resourceId, string reference,
        string phase, string kind, string title, string summary, string module, Dictionary<long, string> recipients, CancellationToken ct, string severity = "Information")
        => new NotificationPublisher(db).PublishAsync(new NotificationOccurrence { SourceType = Source, SourceId = sourceId,
            EventKey = $"{Prefix}{sourceId:D}:{phase}", ResourceType = type, ResourceId = resourceId, Reference = reference,
            Kind = kind, Title = title, Summary = summary, PermissionModule = module, Severity = severity, OccurredAt = DateTimeOffset.UtcNow },
            recipients.Keys, "Participante de la ejecución registrada", ct, recipients);
}
