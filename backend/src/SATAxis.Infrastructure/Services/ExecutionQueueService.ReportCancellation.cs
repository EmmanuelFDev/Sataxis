using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task CompleteCancelledReportAsync(ExecutionQueueItem item, CancellationToken ct)
    {
        if (item.JobType != ExecutionQueueTypes.ReportGeneration || item.Status != ExecutionQueueStatuses.Cancelled) return;
        var at = DateTimeOffset.UtcNow;
        // Conservar archivos ya publicados y estados terminales. El cambio de RowVersion
        // impide que un intento anterior publique después de cancelar.
        await _db.ReportRuns.Where(report => report.ExportQueueItemPublicId == item.PublicId
            && (report.Status == "Pending" || report.Status == "Running"))
            .ExecuteUpdateAsync(setters => setters.SetProperty(report => report.Status, "Cancelled")
                .SetProperty(report => report.CompletedAt, at).SetProperty(report => report.UpdatedAt, at)
                .SetProperty(report => report.Content, string.Empty)
                .SetProperty(report => report.Error, report => report.ReportCode == CertificationRunPdfDocument.ReportCode
                    ? "[PDF_CANCELLED] La exportación PDF fue cancelada antes de completarse."
                    : "[REPORT_EXPORT_CANCELLED] La exportación fue cancelada antes de completarse."), ct);
    }
}
