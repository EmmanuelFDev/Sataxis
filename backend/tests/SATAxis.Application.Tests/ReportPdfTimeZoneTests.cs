using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportPdfTimeZoneTests
{
    [Theory]
    [InlineData("Argentina Standard Time", null, "2026-01-15T13:00:00Z", "America/Buenos_Aires", "10:00:00")]
    [InlineData("America/Buenos_Aires", null, "2026-01-15T13:00:00Z", "America/Buenos_Aires", "10:00:00")]
    [InlineData("Eastern Standard Time", null, "2026-01-15T13:00:00Z", "America/New_York", "08:00:00")]
    [InlineData("Eastern Standard Time", null, "2026-07-15T13:00:00Z", "America/New_York", "09:00:00")]
    [InlineData("America/New_York", null, "2026-07-15T13:00:00Z", "America/New_York", "09:00:00")]
    [InlineData("UTC", null, "2026-01-15T13:00:00Z", "Etc/UTC", "13:00:00")]
    [InlineData("Argentina Standard Time", "Eastern Standard Time", "2026-07-15T13:00:00Z", "America/New_York", "09:00:00")]
    public async Task ExportUsesEquivalentIanaZoneAndKeepsSystemAndHistoricalDates(
        string systemZone, string? savedZone, string instant, string expectedIanaZone, string expectedTime)
    {
        await using var db = CreateDbContext();
        var report = await SeedAsync(db, systemZone, savedZone, DateTimeOffset.Parse(instant));
        var renderer = new BrowserBoundaryRenderer();
        var store = new CapturingArtifactStore();
        var service = new ReportService(db, artifactStore: store, htmlPdfRenderer: renderer);
        var controlChecks = 0;

        await service.GenerateExportAsync(report.PublicId, report.ExportQueueItemPublicId!.Value, _ =>
        {
            controlChecks++;
            return Task.CompletedTask;
        });

        Assert.Equal(expectedIanaZone, renderer.IanaTimeZoneId);
        Assert.Contains(expectedTime, renderer.Html, StringComparison.Ordinal);
        Assert.Equal("Completed", report.Status);
        Assert.Equal("application/pdf", report.ContentType);
        Assert.StartsWith("base64:JVBERi0", store.Content, StringComparison.Ordinal);
        Assert.True(controlChecks >= 2);
        Assert.Equal(systemZone, (await db.SystemParameters.SingleAsync()).Value);
        Assert.Equal(
            savedZone is null
                ? JsonSerializer.Serialize(new { selectedColumns = "fecha,usuario,accion,resultado,ip" })
                : JsonSerializer.Serialize(new { reportTimeZone = savedZone, selectedColumns = "fecha,usuario,accion,resultado,ip" }),
            report.FiltersJson);
        Assert.Equal(DateTimeOffset.Parse(instant), (await db.AuditLogs.SingleAsync()).Timestamp);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Zona horaria inexistente")]
    public async Task InvalidSystemZoneDoesNotPrintInAnInventedZone(string systemZone)
    {
        await using var db = CreateDbContext();
        var report = await SeedAsync(db, systemZone, null, DateTimeOffset.UtcNow);
        var renderer = new BrowserBoundaryRenderer();
        var store = new CapturingArtifactStore();
        var service = new ReportService(db, artifactStore: store, htmlPdfRenderer: renderer);

        await Assert.ThrowsAsync<InvalidTimeZoneException>(() => service.GenerateExportAsync(
            report.PublicId, report.ExportQueueItemPublicId!.Value, _ => Task.CompletedTask));

        Assert.Empty(renderer.Html);
        Assert.Empty(store.Content);
        Assert.NotEqual("Completed", report.Status);
        Assert.Equal(systemZone, (await db.SystemParameters.SingleAsync()).Value);
    }

    private static SataxisDbContext CreateDbContext() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase($"report-pdf-time-zone-{Guid.NewGuid():N}").Options);

    private static async Task<ReportRun> SeedAsync(SataxisDbContext db, string systemZone, string? savedZone, DateTimeOffset at)
    {
        var user = new SysUser { Username = "qa-pdf-zone", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador PDF", IsActive = true };
        db.AddInitialRoleGrants(role);
        db.AddRange(user, role, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = systemZone },
            new AuditLog { Timestamp = at, Username = user.Username, Action = "LoginSucceeded", Result = "Succeeded" });
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        var report = new ReportRun
        {
            RunNumber = "QA-PDF-ZONE", ReportCode = "AUD_LOGIN", Format = "PDF", Status = "Pending",
            ExportRequestId = Guid.NewGuid(), ExportQueueItemPublicId = Guid.NewGuid(),
            ExportRequestedBySysUserPublicId = user.PublicId,
            FiltersJson = savedZone is null
                ? JsonSerializer.Serialize(new { selectedColumns = "fecha,usuario,accion,resultado,ip" })
                : JsonSerializer.Serialize(new { reportTimeZone = savedZone, selectedColumns = "fecha,usuario,accion,resultado,ip" })
        };
        db.ReportRuns.Add(report);
        await db.SaveChangesAsync();
        return report;
    }

    private sealed class BrowserBoundaryRenderer : IHtmlReportPdfRenderer
    {
        public string Html { get; private set; } = string.Empty;
        public string IanaTimeZoneId { get; private set; } = string.Empty;

        public Task<byte[]> RenderAsync(string html, string ianaTimeZoneId, CancellationToken cancellationToken = default)
        {
            Assert.Contains('/', ianaTimeZoneId);
            Html = html;
            IanaTimeZoneId = ianaTimeZoneId;
            return Task.FromResult(Encoding.ASCII.GetBytes("%PDF-1.7\nPrueba de contrato"));
        }
    }

    private sealed class CapturingArtifactStore : IReportArtifactStore
    {
        public Task DeleteAsync(string reference, CancellationToken ct = default) => Task.CompletedTask;
        public string Content { get; private set; } = string.Empty;
        public Task<string> WriteAsync(Guid reportId, string format, string content, CancellationToken cancellationToken = default)
        {
            Content = content;
            return Task.FromResult($"artifact:{reportId:N}.pdf");
        }
        public Task<Stream?> OpenReadAsync(string reference, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream?>(null);
    }
}
