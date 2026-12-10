using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Batch;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ScheduledReportGenerationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ScheduledDefaultAliasUsesTheBoundedCertificationSourceAndUnknownSourcesCannotFallBackToFullReads()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" }); await db.SaveChangesAsync();
        var service = new ReportService(db);
        var page = await service.QueryAsync(new("CERTIFICATION_EXECUTIVE_SUMMARY"));
        Assert.Equal("CERT_CAMPAIGN_RESULTS", page.ReportCode); Assert.Equal(0, page.Total);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.QueryAsync(new("ORIGEN_NO_DECLARADO")));
        Assert.Contains("proveedor acotado", error.Message);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CancellationDoesNotLeaveTheScheduledRunRunningOrDisableItsFutureSchedule()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); using var cancellation = new CancellationTokenSource();
        var job = new ScheduledJob { Code = "EXPECTED_MODEL", Name = "Reporte cancelado", JobType = "Report", IsEnabled = false };
        db.AddRange(job, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" }); await db.SaveChangesAsync();
        var processor = new ScheduledJobExecutionProcessor(db, new ReportService(db, artifactStore: new CancellingStore(cancellation)), null!, null!);
        var request = new ScheduledJobExecutionRequest(job.Id, job.Code, "EXCEL", "{}", false, "", "", 17, "{}", Guid.NewGuid());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processor.ExecuteAsync(request, cancellation.Token));
        await using var verify = fixture.CreateContext();
        Assert.Equal("Cancelled", (await verify.ReportRuns.SingleAsync()).Status);
        Assert.Equal("Cancelled", (await verify.ScheduledJobRuns.SingleAsync()).Status);
        Assert.Equal("Idle", (await verify.ScheduledJobs.SingleAsync()).Status);
    }

    private sealed class CancellingStore(CancellationTokenSource cancellation) : IReportArtifactStore
    {
        public Task DeleteAsync(string reference, CancellationToken ct = default) => Task.CompletedTask;
        private Task<string> Cancel() { cancellation.Cancel(); return Task.FromCanceled<string>(cancellation.Token); }
        public Task<string> WriteAsync(Guid id, string format, Func<Stream, CancellationToken, Task> write, CancellationToken ct = default) => Cancel();
        public Task<string> WriteAsync(Guid id, string format, string content, CancellationToken ct = default) => Cancel();
        public Task<Stream?> OpenReadAsync(string reference, CancellationToken ct = default) => Task.FromResult<Stream?>(null);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AFailedReportDoesNotCompleteItsScheduledExecutionAndKeepsBothOrigins()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var job = new ScheduledJob { Code = "EXPECTED_MODEL", Name = "Modelo esperado programado", JobType = "Report", IsEnabled = false };
        db.AddRange(job, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        // La falta de almacenamiento produce un ReportRun Failed devuelto por el
        // generador real; el programador no debe convertir esa respuesta en éxito.
        var processor = new ScheduledJobExecutionProcessor(db, new ReportService(db), null!, null!);
        var queueId = Guid.NewGuid();
        var request = new ScheduledJobExecutionRequest(job.Id, job.Code, "EXCEL", "{}", false, "", "", 17, "{}", queueId);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => processor.ExecuteAsync(request));
        Assert.Contains("Failed", error.Message);
        await using var verify = fixture.CreateContext();
        var report = await verify.ReportRuns.SingleAsync();
        var execution = await verify.ScheduledJobRuns.SingleAsync();
        Assert.Equal("Failed", report.Status);
        Assert.Equal("Failed", execution.Status);
        Assert.Equal("Failed", (await verify.ScheduledJobs.SingleAsync()).Status);
        Assert.False(report.Content.StartsWith("artifact:", StringComparison.Ordinal));
        using var details = JsonDocument.Parse(execution.DetailsJson);
        Assert.Equal(queueId, details.RootElement.GetProperty("executionQueueItemPublicId").GetGuid());
        Assert.Equal(report.PublicId, details.RootElement.GetProperty("reportRunId").GetGuid());
        var resultNotice = Assert.Single(await verify.NotificationOccurrences.Where(notice => notice.ResourceId == report.PublicId
            && notice.Kind == "ProcessResult").ToListAsync());
        Assert.Equal("Error", resultNotice.Severity);
    }
}
