using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ReportViewRegistrationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewStatusReadsCommittedOwnerPageWhileAnotherTransactionLocksItsJob(bool expired)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var owner = await SeedAsync(setup); var actor = new Actor(owner);
        var other = new SysUser { Username = "otra-persona", Email = "otra-persona@ejemplo.test", IsActive = true };
        setup.Add(other); await setup.SaveChangesAsync();
        setup.Add(new SysUserRole { SysUserId = other.Id, SysRoleId = await setup.SysRoles.Select(role => role.Id).SingleAsync() });
        await setup.SaveChangesAsync();
        var queue = new ExecutionQueueService(setup, actor);
        var service = new ReportService(setup, currentSysUser: actor, queue: queue);
        var id = Guid.NewGuid();
        await service.RequestViewAsync(new(id, new("PLATFORM_CHANGE_EVIDENCE", FiltersJson: "{\"customReportName\":\"Vista confirmada\"}")));
        await setup.ExecutionQueueItems.Where(item => item.PublicId == id)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, ExecutionQueueStatuses.Running));
        setup.ChangeTracker.Clear(); // La toma ocurrió fuera del contexto que registró la solicitud.
        var page = await service.GenerateViewAsync(id);
        var internalId = await setup.ExecutionQueueItems.Where(item => item.PublicId == id).Select(item => item.Id).SingleAsync();
        await queue.CompleteByInternalIdAsync(internalId, new(true, JsonSerializer.Serialize(new { page }, Json)));
        if (expired) await setup.ExecutionQueueItems.Where(item => item.PublicId == id)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.FinishedAt, DateTimeOffset.UtcNow.AddMinutes(-6)));

        await using var locker = new SqlConnection(setup.Database.GetConnectionString()); await locker.OpenAsync();
        await using var transaction = (SqlTransaction)await locker.BeginTransactionAsync();
        await using var command = new SqlCommand("UPDATE sataxis.ExecutionQueueItem SET Status=N'Failed',ResultJson=N'{}' WHERE PublicId=@id;", locker, transaction);
        command.Parameters.AddWithValue("@id", id); await command.ExecuteNonQueryAsync();
        try
        {
            await using var reader = fixture.CreateContext();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var result = await new ReportService(reader, currentSysUser: actor).FindViewAsync(id, timeout.Token);
            Assert.Equal(expired ? "Expired" : "Completed", result!.Status);
            if (expired) Assert.Null(result.Page); else Assert.Equal("Vista confirmada", result.Page!.Title);
            Assert.Null(await new ReportService(reader, currentSysUser: new Actor(other)).FindViewAsync(id, timeout.Token));
        }
        finally { await transaction.RollbackAsync(); }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData("Completed", false)]
    [InlineData("Failed", false)]
    [InlineData("Cancelled", false)]
    [InlineData("Completed", true)]
    [InlineData("Failed", true)]
    [InlineData("Cancelled", true)]
    public async Task ExportStatusReadsCommittedFileAndJobWhileBothRowsAreLocked(string committedQueueStatus, bool certificationPdf)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var owner = await SeedAsync(setup); var actor = new Actor(owner); var request = Guid.NewGuid();
        var job = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.ReportGeneration, QueueName = ExecutionQueueNames.Reports,
            RequestedBySysUserId = owner.Id, Status = committedQueueStatus, FinishedAt = DateTimeOffset.UtcNow
        };
        var runId = Guid.NewGuid();
        var report = new ReportRun
        {
            ReportCode = certificationPdf ? CertificationRunPdfDocument.ReportCode : "AUD_ACTIVITY",
            Format = certificationPdf ? "PDF" : "CSV", Status = committedQueueStatus == "Completed" ? "Completed" : "Running",
            ExportPurpose = certificationPdf ? ReportExportPurposes.CertificationPdf : ReportExportPurposes.Unspecified,
            CertificationRunPublicId = certificationPdf ? runId : null,
            ExportRequestedBySysUserPublicId = owner.PublicId,
            ExportRequestId = request, ExportQueueItemPublicId = job.PublicId
        };
        setup.AddRange(job, report); await setup.SaveChangesAsync();
        await using var locker = new SqlConnection(setup.Database.GetConnectionString()); await locker.OpenAsync();
        await using var transaction = (SqlTransaction)await locker.BeginTransactionAsync();
        await using var command = new SqlCommand("UPDATE sataxis.ExecutionQueueItem SET Status=N'Running' WHERE PublicId=@job; UPDATE sataxis.ReportRun SET Status=N'Pending' WHERE PublicId=@report;", locker, transaction);
        command.Parameters.AddWithValue("@job", job.PublicId); command.Parameters.AddWithValue("@report", report.PublicId);
        await command.ExecuteNonQueryAsync();
        try
        {
            await using var reader = fixture.CreateContext();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var service = new ReportService(reader, currentSysUser: actor, queue: new ExecutionQueueService(reader, actor));
            var result = await service.FindExportAsync(request, timeout.Token);
            Assert.Equal(committedQueueStatus, result!.Status); Assert.Equal(report.PublicId, result.ReportId);
            if (certificationPdf)
            {
                var pdf = await new CertificationRunPdfExportService(reader, null!, new ExecutionQueueService(reader, actor), actor, null!)
                    .FindAsync(runId, request, timeout.Token);
                Assert.Equal(committedQueueStatus, pdf!.Status); Assert.Equal(report.PublicId, pdf.ReportId);
                await setup.SysUserRoles.Where(role => role.SysUserId == owner.Id).ExecuteDeleteAsync(timeout.Token);
                Assert.Null(await service.FindExportAsync(request, timeout.Token));
                Assert.Null(await new CertificationRunPdfExportService(reader, null!, new ExecutionQueueService(reader, actor), actor, null!)
                    .FindAsync(runId, request, timeout.Token));
            }
        }
        finally { await transaction.RollbackAsync(); }
    }
}
