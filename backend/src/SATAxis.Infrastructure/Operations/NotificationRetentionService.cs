using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed class NotificationRetentionService(SataxisDbContext db) : INotificationRetentionService
{
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        var configured = await db.SystemParameters.AsNoTracking().Where(value => value.Key == UserNotificationCenterService.RetentionKey)
            .Select(value => value.Value).SingleOrDefaultAsync(ct);
        var days = int.TryParse(configured, out var parsed) && parsed is >= 1 and <= 3650 ? parsed : 180;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days);
        var pendingReasons = db.AccessRemediationTasks.Where(AccessRemediationReasonPending.Candidates).Select(task => task.PublicId);
        var total = 0;
        while (!ct.IsCancellationRequested)
        {
            var ids = await db.UserNotifications.AsNoTracking().Where(notice => notice.IsRead && notice.ReadAt <= cutoff
                && !(notice.Occurrence.SourceType == RegisteredRunNotice.Source && notice.Occurrence.Kind == "ProcessStarted"
                    && (db.ReportRuns.Any(run => run.PublicId == notice.Occurrence.SourceId && run.CompletedAt == null)
                        || db.CertificationCampaignRuns.Any(run => run.PublicId == notice.Occurrence.SourceId && run.FinishedAt == null)))
                && !(notice.Occurrence.EventKey.StartsWith(IndependentProcessNotice.Prefix) && notice.Occurrence.Kind == "ProcessStarted"
                    && db.ExecutionQueueItems.Any(task => task.PublicId == notice.Occurrence.SourceId && !task.IsDeleted)
                    && !db.NotificationOccurrences.Any(result => result.SourceId == notice.Occurrence.SourceId && result.Kind == "ProcessResult"
                        && result.EventKey.StartsWith(IndependentProcessNotice.Prefix) && result.OccurredAt >= notice.Occurrence.OccurredAt))
                && !(notice.Occurrence.SourceType == ConnectorProcessNotice.Source && notice.Occurrence.Kind == "ProcessStarted"
                    && (db.ExecutionQueueItems.Any(task => task.PublicId == notice.Occurrence.SourceId && !task.IsDeleted
                            && task.Status != "Completed" && task.Status != "Failed" && task.Status != "Cancelled")
                        || db.ConnectorRuns.Any(run => run.PublicId == notice.Occurrence.SourceId && !run.IsDeleted && run.FinishedAt == null)))
                && (notice.Occurrence.Kind != AccessRemediationReasonPending.NotificationKind
                    || !pendingReasons.Contains(notice.Occurrence.SourceId))
                && (!notice.Occurrence.ApprovalWorkflowId.HasValue || db.ApprovalWorkflows.Any(workflow =>
                    workflow.PublicId == notice.Occurrence.ApprovalWorkflowId && workflow.Status != "Pending"
                    && workflow.ResolvedAt.HasValue && workflow.ResolvedAt <= cutoff)))
                .OrderBy(notice => notice.Id).Select(notice => notice.Id).Take(200).ToArrayAsync(ct);
            if (ids.Length == 0) break;
            total += await db.UserNotifications.Where(notice => ids.Contains(notice.Id) && notice.IsRead && notice.ReadAt <= cutoff
                && !(notice.Occurrence.SourceType == RegisteredRunNotice.Source && notice.Occurrence.Kind == "ProcessStarted"
                    && (db.ReportRuns.Any(run => run.PublicId == notice.Occurrence.SourceId && run.CompletedAt == null)
                        || db.CertificationCampaignRuns.Any(run => run.PublicId == notice.Occurrence.SourceId && run.FinishedAt == null)))
                && !(notice.Occurrence.EventKey.StartsWith(IndependentProcessNotice.Prefix) && notice.Occurrence.Kind == "ProcessStarted"
                    && db.ExecutionQueueItems.Any(task => task.PublicId == notice.Occurrence.SourceId && !task.IsDeleted)
                    && !db.NotificationOccurrences.Any(result => result.SourceId == notice.Occurrence.SourceId && result.Kind == "ProcessResult"
                        && result.EventKey.StartsWith(IndependentProcessNotice.Prefix) && result.OccurredAt >= notice.Occurrence.OccurredAt))
                && !(notice.Occurrence.SourceType == ConnectorProcessNotice.Source && notice.Occurrence.Kind == "ProcessStarted"
                    && (db.ExecutionQueueItems.Any(task => task.PublicId == notice.Occurrence.SourceId && !task.IsDeleted
                            && task.Status != "Completed" && task.Status != "Failed" && task.Status != "Cancelled")
                        || db.ConnectorRuns.Any(run => run.PublicId == notice.Occurrence.SourceId && !run.IsDeleted && run.FinishedAt == null)))
                && (notice.Occurrence.Kind != AccessRemediationReasonPending.NotificationKind
                    || !pendingReasons.Contains(notice.Occurrence.SourceId))
                && (!notice.Occurrence.ApprovalWorkflowId.HasValue || db.ApprovalWorkflows.Any(workflow =>
                    workflow.PublicId == notice.Occurrence.ApprovalWorkflowId && workflow.Status != "Pending"
                    && workflow.ResolvedAt.HasValue && workflow.ResolvedAt <= cutoff))).ExecuteDeleteAsync(ct);
        }
        var receiptCutoff = DateTimeOffset.UtcNow.AddHours(-24);
        await db.NotificationBulkOperations.Where(operation => operation.CreatedAt < receiptCutoff).ExecuteDeleteAsync(ct);
        // La ocurrencia se conserva mientras exista cualquier copia personal.
        await db.NotificationOccurrences.Where(occurrence => occurrence.OccurredAt < cutoff
            && !db.UserNotifications.Any(notice => notice.NotificationOccurrenceId == occurrence.Id)
            && (occurrence.SourceType != RegisteredRunNotice.Source
                || !db.ReportRuns.Any(run => run.PublicId == occurrence.SourceId)
                    && !db.CertificationCampaignRuns.Any(run => run.PublicId == occurrence.SourceId)
                    && !db.CertificationItems.Any(item => item.PublicId == occurrence.SourceId))
            && (!occurrence.EventKey.StartsWith(IndependentProcessNotice.Prefix)
                || !db.ExecutionQueueItems.Any(task => task.PublicId == occurrence.SourceId && !task.IsDeleted))
            && (occurrence.SourceType != ConnectorProcessNotice.Source
                || !db.ExecutionQueueItems.Any(task => task.PublicId == occurrence.SourceId && !task.IsDeleted)
                    && !db.ConnectorRuns.Any(run => run.PublicId == occurrence.SourceId && !run.IsDeleted))
            && (occurrence.SourceType != ManualControlNoticeRequest.SourceType
                || !db.ExecutionQueueItems.Any(task => !task.IsDeleted && task.PublicId == occurrence.ExecutionId && task.PauseRequested))
            // La programación mantiene su clave de publicación aunque ya se purgaran sus copias personales.
            && (occurrence.Kind != SATAxis.Application.Notifications.OrganizationalNoticeContext.Kind
                || !db.ExecutionQueueItems.Any(task => task.PublicId == occurrence.SourceId && !task.IsDeleted))
            // La identidad de un cierre no depende de conservar sus copias personales.
            && (occurrence.Kind != "ProcessResult"
                || !(occurrence.SourceType == CatalogModelNotice.SourceType && occurrence.EventKey.StartsWith(CatalogModelNotice.Prefix)
                    || occurrence.SourceType == "Model" && occurrence.EventKey.StartsWith("governedresult:"))
                || !db.ExecutionQueueItems.Any(task => task.PublicId == occurrence.SourceId && !task.IsDeleted))
            // Una confirmación global puede llegar desde otro trabajo mucho después.
            // Conservar su identidad evita repetir el aviso al purgar las copias.
            && (occurrence.Kind != CatalogModelNotice.ControlKind && occurrence.Kind != CatalogModelNotice.AttentionKind
                || !(occurrence.SourceType == CatalogModelNotice.SourceType && occurrence.EventKey.StartsWith(CatalogModelNotice.Prefix)
                    || occurrence.SourceType == "Model" && (occurrence.EventKey.StartsWith(CatalogControlNotice.RequestPrefix)
                        || occurrence.EventKey.StartsWith(CatalogRequestAttentionNotice.Prefix)))
                || !db.ExecutionQueueItems.Any(task => task.PublicId == occurrence.SourceId && !task.IsDeleted))
            && (occurrence.Kind != AccessRemediationReasonPending.NotificationKind || !pendingReasons.Contains(occurrence.SourceId))
            && (!occurrence.ApprovalWorkflowId.HasValue || !db.ApprovalWorkflows.Any(workflow =>
                workflow.PublicId == occurrence.ApprovalWorkflowId && workflow.Status == "Pending"))).ExecuteDeleteAsync(ct);
        return total;
    }
}
