using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportExportCancellationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CancellationUpdatesGenericAndCertificationHistoryWithoutOverwritingTerminalResults()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var code in new[] { "AUD_LOGIN", CertificationRunPdfDocument.ReportCode })
        foreach (var queueStatus in new[] { "Queued", "Scheduled", "Paused", "Retry", "Cancelled" })
        {
            await using var db = fixture.CreateContext();
            var (report, item) = await SeedAsync(db, code, queueStatus);
            var version = report.RowVersion.ToArray();
            var queue = new ExecutionQueueService(db);
            Assert.Equal("Cancelled", (await queue.CancelAsync(item.PublicId, "Cancelación de prueba"))!.Status);
            var cancelled = await db.ReportRuns.AsNoTracking().SingleAsync(x => x.Id == report.Id);
            Assert.Equal("Cancelled", cancelled.Status);
            Assert.NotNull(cancelled.CompletedAt);
            Assert.Empty(cancelled.Content);
            Assert.NotEqual(version, cancelled.RowVersion);
            Assert.StartsWith(code == CertificationRunPdfDocument.ReportCode ? "[PDF_CANCELLED]" : "[REPORT_EXPORT_CANCELLED]", cancelled.Error);
            var reports = new ReportService(db);
            Assert.Equal("Cancelled", (await reports.GetRunAsync(report.PublicId))!.Status);
            Assert.Equal("Cancelled", Assert.Single((await reports.SearchRunsAsync(1, 10, report.RunNumber)).Items).Status);
            var cancelledVersion = cancelled.RowVersion.ToArray();
            await queue.CancelAsync(item.PublicId, "Repetición de cancelación");
            Assert.Equal(cancelledVersion, (await db.ReportRuns.AsNoTracking().SingleAsync(x => x.Id == report.Id)).RowVersion);
        }
        foreach (var status in new[] { "Completed", "Failed", "Cancelled" })
        {
            await using var db = fixture.CreateContext();
            var (report, item) = await SeedAsync(db, "AUD_LOGIN", "Paused");
            report.Status = status;
            report.Content = status == "Completed" ? "artifact:resultado-final.pdf" : "";
            report.Error = status == "Failed" ? "Fallo original" : "";
            report.CompletedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
            var version = report.RowVersion.ToArray();
            await new ExecutionQueueService(db).CancelAsync(item.PublicId, "Conservar resultado terminal");
            var preserved = await db.ReportRuns.AsNoTracking().SingleAsync(x => x.Id == report.Id);
            Assert.Equal(version, preserved.RowVersion);
            Assert.Equal(status, preserved.Status);
            Assert.Equal(report.Content, preserved.Content);
            Assert.Equal(report.Error, preserved.Error);
            Assert.Equal(report.CompletedAt, preserved.CompletedAt);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task RunningCancellationIsReconciledWhenWorkerAcknowledgesAndLateWriterCannotPublish()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext())
        {
            var (report, item) = await SeedAsync(db, "AUD_LOGIN", "Running");
            report.Status = "Running";
            item.Attempts = 1;
            await db.SaveChangesAsync();
            var queue = new ExecutionQueueService(db);
            var requested = await queue.CancelAsync(item.PublicId, "Detener exportación en curso");
            Assert.Equal("Running", requested!.Status);
            Assert.True(requested.CancelRequested);
            Assert.Equal("Cancelled", (await queue.CompleteByInternalIdAsync(item.Id,
                new CompleteExecutionQueueItemRequest(false, ErrorCode: "EXECUTION_CONTROL_REQUESTED")))!.Status);
            var stopped = await db.ReportRuns.AsNoTracking().SingleAsync(x => x.Id == report.Id);
            Assert.Equal("Cancelled", stopped.Status);
            Assert.Empty(stopped.Content);
        }

        await using var writer = fixture.CreateContext();
        var (lateReport, lateItem) = await SeedAsync(writer, "AUD_LOGIN", "Paused");
        // El artefacto termina después de cancelar desde otro contexto. Se simula
        // un callback de control atrasado: RowVersion debe impedir la publicación.
        var store = new ReportExportCancellationTests.Store(async () =>
        {
            await using var control = fixture.CreateContext();
            await new ExecutionQueueService(control).CancelAsync(lateItem.PublicId, "Cancelar antes de publicar");
        });
        var exporter = new ReportService(writer, artifactStore: store,
            htmlPdfRenderer: new ReportExportCancellationTests.Renderer(() => { }));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => exporter.GenerateExportAsync(
            lateReport.PublicId, lateItem.PublicId, _ => Task.CompletedTask));
        await using var read = fixture.CreateContext();
        var final = await read.ReportRuns.AsNoTracking().SingleAsync(x => x.Id == lateReport.Id);
        Assert.Equal("Cancelled", final.Status);
        Assert.Empty(final.Content);
        Assert.Equal("Cancelled", (await read.ExecutionQueueItems.SingleAsync(x => x.Id == lateItem.Id)).Status);
        Assert.Equal(1, store.Writes);
    }

    private static async Task<(ReportRun Report, ExecutionQueueItem Item)> SeedAsync(SataxisDbContext db, string code, string status)
    {
        var report = await ReportExportCancellationTests.SeedExportAsync(db);
        report.ReportCode = code;
        var item = new ExecutionQueueItem
        {
            PublicId = report.ExportQueueItemPublicId!.Value, JobType = ExecutionQueueTypes.ReportGeneration,
            QueueName = ExecutionQueueNames.Reports, EntityType = nameof(ReportRun), EntityId = report.Id, Status = status
        };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();
        return (report, item);
    }
}
