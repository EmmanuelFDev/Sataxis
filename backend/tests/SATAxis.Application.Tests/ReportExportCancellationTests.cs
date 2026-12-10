using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportExportCancellationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportRevocationPreventsGenerationOrDiscardsTheUnpublishedArtifact(bool whileGenerating)
    {
        await using var db = MemoryDb();
        var report = await SeedExportAsync(db);
        var assignment = await db.SysUserRoles.SingleAsync();
        async Task RevokeAsync()
        {
            db.SysUserRoles.Remove(assignment);
            await db.SaveChangesAsync();
        }

        if (!whileGenerating) await RevokeAsync();
        var store = new Store(whileGenerating ? RevokeAsync : null);
        var service = new ReportService(db, artifactStore: store, htmlPdfRenderer: new Renderer(() => { }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GenerateExportAsync(report.PublicId,
            report.ExportQueueItemPublicId!.Value, _ => Task.CompletedTask));

        await db.Entry(report).ReloadAsync();
        Assert.Equal("Failed", report.Status);
        Assert.Empty(report.Content);
        Assert.Equal(whileGenerating ? 1 : 0, store.Writes);
        Assert.Equal(whileGenerating ? 1 : 0, store.Deletes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ControlAfterWritingDiscardsOnlyTheUnpublishedArtifact(bool cancelled)
    {
        await using var db = MemoryDb(); var report = await SeedExportAsync(db); var written = false;
        var store = new Store(() => { written = true; return Task.CompletedTask; });
        var service = new ReportService(db, artifactStore: store, htmlPdfRenderer: new Renderer(() => { }));
        await Assert.ThrowsAsync<ReportExportControlException>(() => service.GenerateExportAsync(report.PublicId, report.ExportQueueItemPublicId!.Value,
            _ => written ? throw new ReportExportControlException("Control después de escribir", cancelled) : Task.CompletedTask));
        await db.Entry(report).ReloadAsync();
        Assert.Equal(cancelled ? "Cancelled" : "Pending", report.Status); Assert.Empty(report.Content);
        Assert.Equal(1, store.Writes); Assert.Equal(1, store.Deletes);
    }

    [Theory]
    [InlineData(true, "Cancelled")]
    [InlineData(false, "Pending")]
    public async Task ControlAfterRenderingDoesNotPublishOrBecomeATechnicalFailure(bool cancelled, string expectedStatus)
    {
        await using var db = MemoryDb();
        var report = await SeedExportAsync(db);
        var rendered = false;
        var store = new Store();
        var service = new ReportService(db, artifactStore: store, htmlPdfRenderer: new Renderer(() => rendered = true));
        var exception = await Assert.ThrowsAsync<ReportExportControlException>(() => service.GenerateExportAsync(
            report.PublicId, report.ExportQueueItemPublicId!.Value,
            _ => rendered ? throw new ReportExportControlException("Control de prueba", cancelled) : Task.CompletedTask));

        await db.Entry(report).ReloadAsync();
        Assert.Equal(cancelled, exception.Cancelled);
        Assert.Equal(expectedStatus, report.Status);
        Assert.Equal(cancelled, report.CompletedAt.HasValue);
        Assert.Empty(report.Content);
        Assert.Equal(0, store.Writes);
        if (!cancelled) Assert.Empty(report.Error);
    }

    [Theory]
    [InlineData(null, "Pending")]
    [InlineData(false, "Pending")]
    [InlineData(true, "Cancelled")]
    public async Task InterruptedRenderingDistinguishesShutdownPauseAndCancellation(bool? cancelled, string expectedStatus)
    {
        await using var db = MemoryDb();
        var report = await SeedExportAsync(db);
        using var stop = new CancellationTokenSource();
        var store = new Store();
        var service = new ReportService(db, artifactStore: store, htmlPdfRenderer: new Renderer(() =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        }));
        var error = await Record.ExceptionAsync(() => service.GenerateExportAsync(report.PublicId,
            report.ExportQueueItemPublicId!.Value, _ => stop.IsCancellationRequested && cancelled.HasValue
                ? throw new ReportExportControlException("Control de prueba", cancelled.Value) : Task.CompletedTask, stop.Token));

        await db.Entry(report).ReloadAsync();
        if (cancelled.HasValue) Assert.Equal(cancelled.Value, Assert.IsType<ReportExportControlException>(error).Cancelled);
        else Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Equal(expectedStatus, report.Status);
        Assert.Equal(cancelled == true, report.CompletedAt.HasValue);
        Assert.Empty(report.Content);
        Assert.Equal(0, store.Writes);
    }

    [Fact]
    public async Task CancelledExportCannotRestartAndTechnicalFailureRemainsFailed()
    {
        await using var db = MemoryDb();
        var report = await SeedExportAsync(db);
        report.Status = "Cancelled";
        await db.SaveChangesAsync();
        var store = new Store();
        var service = new ReportService(db, artifactStore: store,
            htmlPdfRenderer: new Renderer(() => throw new InvalidOperationException("Fallo de impresión de prueba")));
        await Assert.ThrowsAsync<ReportExportControlException>(() => service.GenerateExportAsync(
            report.PublicId, report.ExportQueueItemPublicId!.Value, _ => Task.CompletedTask));
        Assert.Equal("Cancelled", report.Status);
        report.Status = "Pending";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GenerateExportAsync(
            report.PublicId, report.ExportQueueItemPublicId!.Value, _ => Task.CompletedTask));
        await db.Entry(report).ReloadAsync();
        Assert.Equal("Failed", report.Status);
        Assert.NotEmpty(report.Error);
        Assert.Empty(report.Content);
        Assert.Equal(0, store.Writes);
    }

    [Theory]
    [InlineData("Pending", "")]
    [InlineData("Running", "artifact:parcial.pdf")]
    [InlineData("Cancelled", "artifact:cancelado.json")]
    [InlineData("Failed", "base64:JVBERi0=")]
    public async Task DownloadRejectsEveryUnfinishedFormatBeforeOpeningArtifacts(string status, string content)
    {
        await using var db = MemoryDb();
        var report = await SeedExportAsync(db);
        report.Status = status;
        report.Format = "JSON";
        report.Content = content;
        await db.SaveChangesAsync();
        var requester = await CertificationPdfRequester.ReadAsync(db, report.ExportRequestedBySysUserPublicId, default);
        var controller = new ReportsController(null!, new ReportService(db, currentSysUser: requester), null!)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        Assert.IsType<ConflictObjectResult>(await controller.Download(report.PublicId, default));
    }

    [Fact]
    public async Task RevocationDeniesContinuationAndNewDownload()
    {
        await using var db = MemoryDb();
        var report = await SeedExportAsync(db);
        report.Status = "Completed";
        report.Format = "CSV";
        report.ContentType = "text/csv";
        report.Content = $"artifact:{report.PublicId:N}.csv";
        await db.SaveChangesAsync();

        var requester = await CertificationPdfRequester.ReadAsync(db, report.ExportRequestedBySysUserPublicId, default);
        var contents = "Código,Nombre\r\nQA,Entrada de prueba\r\n";
        var bytes = Encoding.UTF8.GetBytes(contents);
        await using var openFile = new MemoryStream(bytes);
        var reports = new ReportService(db, currentSysUser: requester);
        var controller = new ReportsController(null!, reports, null!,
            artifacts: new Store(onRead: () => openFile))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var response = Assert.IsType<FileStreamResult>(await controller.Download(report.PublicId, default));
        Assert.Equal(bytes[0], response.FileStream.ReadByte());
        Assert.True(await reports.CanContinueDownloadAsync(report.PublicId));

        db.Remove(await db.SysRoleResourcePermissions.SingleAsync(grant => grant.PermissionKey == ReportRunPermissions.Download));
        await db.SaveChangesAsync();

        Assert.False(await reports.CanContinueDownloadAsync(report.PublicId));
        Assert.IsType<ForbidResult>(await controller.Download(report.PublicId, default));
    }

    [Fact]
    public async Task CompletedGenericReportKeepsItsDownload()
    {
        await using var db = MemoryDb();
        var report = await SeedExportAsync(db);
        report.Status = "Completed";
        report.Format = "JSON";
        report.ContentType = "application/json";
        report.Content = "{\"total\":0}";
        await db.SaveChangesAsync();
        var requester = await CertificationPdfRequester.ReadAsync(db, report.ExportRequestedBySysUserPublicId, default);
        var controller = new ReportsController(null!, new ReportService(db, currentSysUser: requester), null!)
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var result = Assert.IsType<FileContentResult>(await controller.Download(report.PublicId, default));
        Assert.Equal(report.Content, Encoding.UTF8.GetString(result.FileContents));
        Assert.Equal("application/json", result.ContentType);
        Assert.EndsWith(".json", result.FileDownloadName);
    }

    private static SataxisDbContext MemoryDb() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase($"report-export-control-{Guid.NewGuid():N}").Options);

    internal static async Task<ReportRun> SeedExportAsync(SataxisDbContext db)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var user = new SysUser { Username = "export-" + suffix, Email = suffix + "@example.test", IsActive = true };
        var role = await db.SysRoles.FirstOrDefaultAsync(x => x.Code == SysRoleCodes.IamAdministrator)
            ?? new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador", IsActive = true };
        if (role.Id == 0) db.AddInitialRoleGrants(role);
        db.SysUsers.Add(user);
        if (!await db.SystemParameters.AnyAsync(x => x.Key == SystemTimeZoneParameter.Key))
            db.SystemParameters.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        var report = new ReportRun
        {
            RunNumber = "QA-" + Guid.NewGuid().ToString("N"), ReportCode = "AUD_LOGIN", Format = "PDF",
            Status = "Pending", ExportRequestId = Guid.NewGuid(), ExportQueueItemPublicId = Guid.NewGuid(),
            ExportRequestedBySysUserPublicId = user.PublicId
        };
        db.ReportRuns.Add(report);
        await db.SaveChangesAsync();
        return report;
    }

    internal sealed class Renderer(Action render) : IHtmlReportPdfRenderer
    {
        public Task<byte[]> RenderAsync(string html, string ianaTimeZoneId, CancellationToken cancellationToken = default)
        {
            render();
            return Task.FromResult(Encoding.ASCII.GetBytes("%PDF-1.7\nPrueba de control"));
        }
    }

    internal sealed class Store(Func<Task>? onWrite = null, Func<Stream>? onRead = null) : IReportArtifactStore
    {
        public int Deletes { get; private set; }
        public Task DeleteAsync(string reference, CancellationToken ct = default) { Deletes++; return Task.CompletedTask; }
        public int Writes { get; private set; }
        public async Task<string> WriteAsync(Guid reportId, string format, Func<Stream, CancellationToken, Task> write, CancellationToken ct = default)
        {
            await using var stream = new MemoryStream();
            await write(stream, ct);
            return await WriteAsync(reportId, format, string.Empty, ct);
        }

        public async Task<string> WriteAsync(Guid reportId, string format, string content, CancellationToken cancellationToken = default)
        {
            Writes++;
            if (onWrite is not null) await onWrite();
            return $"artifact:{reportId:N}.pdf";
        }
        public Task<Stream?> OpenReadAsync(string reference, CancellationToken cancellationToken = default)
            => Task.FromResult(onRead?.Invoke());
    }
}
