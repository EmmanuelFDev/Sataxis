using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationPdfExportSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task RevokingPdfExportWhileTheWorkerWritesDiscardsTheUnpublishedFile()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var document = CertificationPdfTestDocument.Create();
        var user = new SysUser { Username = "pdf-revocation-test", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador PDF", IsActive = true };
        db.SysUsers.Add(user);
        db.AddInitialRoleGrants(role);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();

        var store = new ReportExportCancellationTests.Store(async () =>
        {
            await using var administrative = fixture.CreateContext();
            var export = await administrative.SysRoleResourcePermissions.SingleAsync(grant => grant.SysRoleId == role.Id
                && grant.PermissionKey == CertificationCampaignRunPermissions.ExportPdf);
            administrative.Remove(export);
            await administrative.SaveChangesAsync();
        });
        var service = Create(db, new Actor(user.PublicId, user.Username), document, new Renderer("Revocación"), store);
        var request = (await service.RequestAsync(document.Data.Detail.Run.Id, new(Guid.NewGuid()), default))!;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GenerateAsync(request.ReportId, request.QueueItemId,
            _ => Task.CompletedTask, default));

        var report = await db.ReportRuns.AsNoTracking().SingleAsync(item => item.PublicId == request.ReportId);
        Assert.Equal("Failed", report.Status);
        Assert.Empty(report.Content);
        Assert.Equal(1, store.Writes);
        Assert.Equal(1, store.Deletes);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task StreamedPdfKeepsItsFrozenSnapshotAndRemovesOnlyTheStaleAttemptFile()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var document = CertificationPdfTestDocument.Create(); var user = new SysUser { Username = "pdf-artifact-test", IsActive = true };
        var root = Path.Combine(Path.GetTempPath(), "sataxis-pdf-artifact-test", Guid.NewGuid().ToString("N"));
        var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
        try
        {
            CertificationRunPdfExportResult requested; string frozen;
            var actor = new Actor(user.PublicId, user.Username);
            await using (var setup = fixture.CreateContext())
            {
                var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador PDF", IsActive = true };
                setup.AddRange(user, role); await setup.SaveChangesAsync();
                setup.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await setup.SaveChangesAsync();
                requested = (await Create(setup, actor, document, store: store).RequestAsync(document.Data.Detail.Run.Id, new(Guid.NewGuid()), default))!;
                frozen = await setup.ReportRuns.AsNoTracking().Select(row => row.PdfSnapshotJson).SingleAsync();
            }
            var old = new BlockingRenderer("archivo-anterior");
            await using var firstDb = fixture.CreateContext();
            var previous = Create(firstDb, actor, document, old, store).GenerateAsync(requested.ReportId, requested.QueueItemId, _ => Task.CompletedTask, default);
            await old.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
            try
            {
                await using var currentDb = fixture.CreateContext();
                await Create(currentDb, actor, document, new Renderer("archivo-vigente"), store)
                    .GenerateAsync(requested.ReportId, requested.QueueItemId, _ => Task.CompletedTask, default);
            }
            finally { old.Release.TrySetResult(); }
            await previous;
            await using var read = fixture.CreateContext(); var result = await read.ReportRuns.AsNoTracking().SingleAsync();
            Assert.Equal("Completed", result.Status); Assert.Equal(frozen, result.PdfSnapshotJson); Assert.StartsWith("artifact:", result.Content);
            await using var file = await store.OpenReadAsync(result.Content); Assert.NotNull(file);
            using var reader = new StreamReader(file); Assert.Equal("%PDF-1.7\narchivo-vigente", await reader.ReadToEndAsync());
            Assert.Single(Directory.EnumerateFiles(root, "*.pdf", SearchOption.AllDirectories));
        }
        finally
        {
            var parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "sataxis-pdf-artifact-test")) + Path.DirectorySeparatorChar;
            var resolved = Path.GetFullPath(root); Assert.StartsWith(parent, resolved, StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task LargePdfAboveSixtyFourMiBIsPublishedAndDownloadedWithoutTruncation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var document = CertificationPdfTestDocument.Create();
        var user = new SysUser { Username = "pdf-volume-test", IsActive = true };
        await using (var setup = fixture.CreateContext())
        {
            var role = await setup.SysRoles.FirstOrDefaultAsync(x => x.Code == SysRoleCodes.IamAdministrator)
                ?? new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador PDF", IsActive = true };
            if (role.Id == 0) setup.SysRoles.Add(role);
            setup.SysUsers.Add(user);
            await setup.SaveChangesAsync();
            setup.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
            await setup.SaveChangesAsync();
        }
        var actor = new Actor(user.PublicId, user.Username);
        // El doble acredita transporte y persistencia. La validez visual se prueba con Chromium.
        var content = new byte[65 * 1024 * 1024];
        Encoding.ASCII.GetBytes("%PDF-1.7\n").CopyTo(content, 0);
        content[^1] = 123;
        var expectedHash = SHA256.HashData(content);
        var requestId = Guid.NewGuid();
        CertificationRunPdfExportResult requested;
        await using (var db = fixture.CreateContext())
        {
            var service = Create(db, actor, document, new ContentRenderer(content));
            requested = (await service.RequestAsync(document.Data.Detail.Run.Id, new(requestId), default))!;
            await service.GenerateAsync(requested.ReportId, requested.QueueItemId, _ => Task.CompletedTask, default);
        }
        await using (var read = fixture.CreateContext())
        {
            Assert.Equal("Completed", await read.ReportRuns.AsNoTracking().Select(x => x.Status).SingleAsync());
            var service = Create(read, actor, document, new ContentRenderer(content));
            Assert.Equal("Completed", (await service.FindAsync(document.Data.Detail.Run.Id, requestId, default))!.Status);
            Assert.Equal(requested.ReportId, (await service.RequestAsync(document.Data.Detail.Run.Id, new(requestId), default))!.ReportId);
            Assert.Single(await read.ExecutionQueueItems.ToListAsync());
            var reports = new ReportService(read, currentSysUser: actor);
            foreach (var sort in new[] { "requestedAt", "report", "context", "status" })
            {
                var item = Assert.Single((await reports.SearchRunsAsync(1, 10, null, sortBy: sort)).Items);
                Assert.Equal(requested.ReportId, item.PublicId);
                Assert.Equal("Completed", item.Status);
                Assert.Empty(item.Content);
                Assert.Empty(item.PdfSnapshotJson);
            }
            var controller = new ReportsController(null!, new ReportService(read, currentSysUser: actor), null!)
                { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            var file = Assert.IsType<FileStreamResult>(await controller.Download(requested.ReportId, default));
            Assert.Equal("application/pdf", file.ContentType);
            await using var downloaded = file.FileStream;
            Assert.Equal(expectedHash, await SHA256.HashDataAsync(downloaded));
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task PdfExportPersistsFrozenRequestsProtectsConcurrentPublicationAndFiltersDownloads()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var document = CertificationPdfTestDocument.Create();
        var user = new SysUser { Username = "pdf-export-test", IsActive = true };
        await using (var setup = fixture.CreateContext())
        {
            Assert.False(setup.Database.HasPendingModelChanges());
            var role = await setup.SysRoles.FirstOrDefaultAsync(x => x.Code == SysRoleCodes.IamAdministrator)
                ?? new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador PDF", IsActive = true };
            if (role.Id == 0) setup.SysRoles.Add(role);
            setup.SysUsers.Add(user); await setup.SaveChangesAsync();
            setup.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
            await setup.SaveChangesAsync();
        }
        var actor = new Actor(user.PublicId, user.Username);
        var requestId = Guid.NewGuid();
        var sections = new CertificationPdfSections(Results: false, ExternalAccounts: false, Timeline: false, PersonDetails: false);
        var request = new CertificationRunPdfRequest(requestId, sections);
        CertificationRunPdfExportResult requested;
        string frozen;
        await using (var db = fixture.CreateContext())
        {
            var service = Create(db, actor, document);
            await Assert.ThrowsAsync<ArgumentException>(() => service.RequestAsync(document.Data.Detail.Run.Id,
                new(Guid.NewGuid(), new(false, false, false, false, false, false, false)), default));
            Assert.Empty(await db.ReportRuns.ToListAsync());
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
            requested = (await service.RequestAsync(document.Data.Detail.Run.Id, request, default))!;
            Assert.Equal("Pending", requested.Status);
            var controller = new ReportsController(null!, new ReportService(db, currentSysUser: actor), null!);
            controller.ControllerContext = new() { HttpContext = new DefaultHttpContext() };
            Assert.IsType<ConflictObjectResult>(await controller.Download(requested.ReportId, default));
            var repeated = (await service.RequestAsync(document.Data.Detail.Run.Id, request, default))!;
            Assert.Equal(requested.ReportId, repeated.ReportId);
            Assert.Equal(requested.QueueItemId, repeated.QueueItemId);
            Assert.Equal(requested.Status, repeated.Status);
            Assert.Single(await db.ReportRuns.ToListAsync());
            Assert.Single(await db.ExecutionQueueItems.ToListAsync());
            frozen = (await db.ReportRuns.AsNoTracking().SingleAsync()).PdfSnapshotJson;
            var persisted = JsonSerializer.Deserialize<CertificationRunPdfDocument>(frozen, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Contains("Persona 001", persisted.Data.People[0].PersonResult.Person.PersonName);
            Assert.Equal(sections, persisted.Sections);
            var filters = JsonSerializer.Deserialize<CertificationRunPdfExportFilters>(
                (await db.ReportRuns.AsNoTracking().SingleAsync()).FiltersJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal(sections, filters.Sections);
            await Assert.ThrowsAsync<ArgumentException>(() => service.RequestAsync(Guid.NewGuid(), request, default));
            await Assert.ThrowsAsync<ArgumentException>(() => service.RequestAsync(document.Data.Detail.Run.Id,
                request with { Sections = sections with { PersonDetails = true } }, default));
            Assert.Single(await db.ReportRuns.ToListAsync());
        }
        var old = new BlockingRenderer("intento-anterior");
        await using var firstDb = fixture.CreateContext();
        var first = Create(firstDb, actor, document, old).GenerateAsync(requested.ReportId, requested.QueueItemId, _ => Task.CompletedTask, default);
        await old.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await using (var secondDb = fixture.CreateContext())
        {
            var renderer = new Renderer("intento-vigente");
            await Create(secondDb, actor, document, renderer).GenerateAsync(requested.ReportId, requested.QueueItemId, _ => Task.CompletedTask, default);
            Assert.Equal(sections, renderer.RenderedSections);
        }
        old.Release.SetResult(); await first;
        await using (var read = fixture.CreateContext())
        {
            var report = await read.ReportRuns.AsNoTracking().SingleAsync();
            Assert.Equal("Completed", report.Status);
            Assert.Equal(frozen, report.PdfSnapshotJson);
            Assert.Equal("%PDF-1.7\nintento-vigente", Encoding.UTF8.GetString(Convert.FromBase64String(report.Content[7..])));
            Assert.NotNull(await new ReportService(read, currentSysUser: actor).GetRunAsync(requested.ReportId));
            Assert.Null(await new ReportService(read).GetRunAsync(requested.ReportId));
            var controller = new ReportsController(null!, new ReportService(read, currentSysUser: actor), null!)
                { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            var file = Assert.IsType<FileContentResult>(await controller.Download(requested.ReportId, default));
            Assert.Equal("application/pdf", file.ContentType); Assert.EndsWith(".pdf", file.FileDownloadName);
            Assert.StartsWith("%PDF-", Encoding.UTF8.GetString(file.FileContents));
        }
        await using (var cancelledDb = fixture.CreateContext())
        {
            var service = Create(cancelledDb, actor, document, new Renderer("no-publicar"));
            var next = (await service.RequestAsync(document.Data.Detail.Run.Id, new(Guid.NewGuid()), default))!;
            await Assert.ThrowsAsync<CertificationPdfControlException>(() => service.GenerateAsync(next.ReportId, next.QueueItemId,
                _ => throw new CertificationPdfControlException("Cancelada para la prueba", true), default));
            var cancelled = await cancelledDb.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == next.ReportId);
            Assert.Equal("Cancelled", cancelled.Status); Assert.Empty(cancelled.Content);
            var paused = (await service.RequestAsync(document.Data.Detail.Run.Id, new(Guid.NewGuid()), default))!;
            await Assert.ThrowsAsync<CertificationPdfControlException>(() => service.GenerateAsync(paused.ReportId, paused.QueueItemId,
                _ => throw new CertificationPdfControlException("Pausada para la prueba", false), default));
            Assert.Equal("Pending", (await cancelledDb.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == paused.ReportId)).Status);
            var blocked = new BlockingRenderer("Detención del servicio");
            var controlled = Create(cancelledDb, actor, document, blocked);
            var interrupted = (await controlled.RequestAsync(document.Data.Detail.Run.Id, new(Guid.NewGuid()), default))!;
            using (var shutdown = new CancellationTokenSource())
            {
                var work = controlled.GenerateAsync(interrupted.ReportId, interrupted.QueueItemId, _ => Task.CompletedTask, shutdown.Token);
                await blocked.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)); shutdown.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
                Assert.Equal("Pending", (await cancelledDb.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == interrupted.ReportId)).Status);
            }
            blocked = new BlockingRenderer("Cancelación administrativa");
            controlled = Create(cancelledDb, actor, document, blocked);
            interrupted = (await controlled.RequestAsync(document.Data.Detail.Run.Id, new(Guid.NewGuid()), default))!;
            using (var cancel = new CancellationTokenSource())
            {
                var work = controlled.GenerateAsync(interrupted.ReportId, interrupted.QueueItemId, _ => cancel.IsCancellationRequested
                    ? throw new CertificationPdfControlException("Cancelada durante la impresión", true) : Task.CompletedTask, cancel.Token);
                await blocked.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)); cancel.Cancel();
                await Assert.ThrowsAsync<CertificationPdfControlException>(() => work);
                Assert.Equal("Cancelled", (await cancelledDb.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == interrupted.ReportId)).Status);
            }
            var queued = (await service.RequestAsync(document.Data.Detail.Run.Id, new(Guid.NewGuid()), default))!;
            await new ExecutionQueueService(cancelledDb, actor).CancelAsync(queued.QueueItemId, "Cancelación antes de generar");
            var stopped = await cancelledDb.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == queued.ReportId);
            Assert.Equal("Cancelled", stopped.Status); Assert.Empty(stopped.Content);
            Assert.Equal("Cancelled", (await new ReportService(cancelledDb, currentSysUser: actor).GetRunAsync(queued.ReportId))!.Status);
            var role = await cancelledDb.SysUserRoles.SingleAsync(x => x.SysUserId == user.Id);
            cancelledDb.SysUserRoles.Remove(role); await cancelledDb.SaveChangesAsync();
            Assert.Null(await new ReportService(cancelledDb, currentSysUser: actor).GetRunAsync(requested.ReportId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GenerateAsync(paused.ReportId, paused.QueueItemId, _ => Task.CompletedTask, default));
            Assert.Equal("Failed", (await cancelledDb.ReportRuns.AsNoTracking().SingleAsync(x => x.PublicId == paused.ReportId)).Status);
        }
    }

    private static CertificationRunPdfExportService Create(SataxisDbContext db, Actor actor, CertificationRunPdfDocument document, ICertificationPdfRenderer? renderer = null,
        IReportArtifactStore? store = null)
    {
        var campaigns = DispatchProxy.Create<ICertificationCampaignApplicationService, CampaignProxy>();
        ((CampaignProxy)campaigns).Data = document.Data;
        return new(db, campaigns, new ExecutionQueueService(db, actor), actor, new Zone(), renderer, artifacts: store);
    }
    public class CampaignProxy : DispatchProxy
    {
        public CertificationRunPdfData Data { get; set; } = null!;
        protected override object? Invoke(MethodInfo? target, object?[]? arguments)
            => target?.Name == nameof(ICertificationCampaignApplicationService.GetPdfDataAsync)
                ? Task.FromResult<CertificationRunPdfData?>(Data) : throw new NotSupportedException("La prueba sólo admite la lectura del PDF.");
    }
    private sealed class Actor(Guid id, string username) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public string Username => username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => ""; public string CorrelationId => ""; public string RequestPath => ""; public string HttpMethod => "";
    }
    private sealed class Zone : ISystemTimeZoneProvider
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken ct = default) => Task.FromResult(TimeZoneInfo.Utc);
        public Task<SystemTimeZoneDescriptor> GetDescriptorAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
    private class Renderer(string marker) : ICertificationPdfRenderer
    {
        public CertificationPdfSections? RenderedSections { get; private set; }
        public virtual Task<byte[]> RenderAsync(CertificationRunPdfDocument document, CancellationToken ct)
        {
            RenderedSections = document.Sections;
            return Task.FromResult(Encoding.UTF8.GetBytes("%PDF-1.7\n" + marker));
        }
    }
    private sealed class ContentRenderer(byte[] content) : ICertificationPdfRenderer
    {
        public Task<byte[]> RenderAsync(CertificationRunPdfDocument document, CancellationToken ct)
            => Task.FromResult(content);
    }
    private sealed class BlockingRenderer(string marker) : Renderer(marker)
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async Task<byte[]> RenderAsync(CertificationRunPdfDocument document, CancellationToken ct)
        { Started.SetResult(); await Release.Task.WaitAsync(ct); return await base.RenderAsync(document, ct); }
    }
}
