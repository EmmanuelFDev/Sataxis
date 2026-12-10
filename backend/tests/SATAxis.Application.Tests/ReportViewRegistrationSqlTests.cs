using System.Text.Json;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class ReportViewRegistrationSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AnExportDoesNotConsumeTheViewLaneAndViewsKeepTheirOwnConcurrencyLimit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var owner = await SeedAsync(db);
        var queue = new ExecutionQueueService(db, new Actor(owner));
        var originalSettings = await queue.GetSettingsAsync();
        Assert.Equal(1, originalSettings.Queues.Single(row => row.QueueName == ExecutionQueueNames.ReportViews).MaxConcurrency);
        await queue.EnqueueAsync(new(ExecutionQueueTypes.ReportGeneration, QueueName: ExecutionQueueNames.Reports));
        var export = await queue.ClaimNextAsync("export-running", TimeSpan.FromMinutes(2));
        Assert.NotNull(export); Assert.Equal(ExecutionQueueNames.Reports, export.QueueName);
        var views = new ReportService(db, currentSysUser: new Actor(owner), queue: queue);
        var first = Guid.NewGuid();
        await views.RequestViewAsync(new(first, new("AUD_ACTIVITY")));
        await views.RequestViewAsync(new(Guid.NewGuid(), new("APPROVAL_HISTORY")));
        Assert.True(await views.HasPendingViewAsync(1));
        var view = await queue.ClaimNextAsync("view-running", TimeSpan.FromMinutes(2));
        Assert.NotNull(view); Assert.Equal(first, view.PublicId); Assert.Equal(ExecutionQueueNames.ReportViews, view.QueueName);
        Assert.False(await views.HasPendingViewAsync(1));
        Assert.Null(await queue.ClaimNextAsync("third-worker", TimeSpan.FromMinutes(2)));
        Assert.Equal(originalSettings.Threads, (await queue.GetSettingsAsync()).Threads);
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(row => row.Status == ExecutionQueueStatuses.Running));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task HttpRequestIsHandledByTheRealWorkerHandlerAndReturnsOnlyItsBoundedPage()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        SysUser owner;
        await using (var seed = fixture.CreateContext()) owner = await SeedAsync(seed);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var actor = new Actor(owner);
            return new ReportViewsController(new ReportService(db, currentSysUser: actor, queue: new ExecutionQueueService(db, actor)));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var request = new ReportViewRequest(Guid.NewGuid(), new("PLATFORM_CHANGE_EVIDENCE", Page: 99999, PageSize: 500));
        Assert.Equal(HttpStatusCode.Accepted, await fixture.SendAsync(HttpMethod.Post, "/api/reports/views", JsonSerializer.Serialize(request, Json)));
        var queued = JsonSerializer.Deserialize<ReportViewResult>(fixture.LastResponseBody, Json)!;
        Assert.Equal(request.RequestId, queued.RequestId);
        Assert.Null(queued.Page);

        // Una opción global puede cambiar mientras el pedido espera en cola.
        // El reenvío conserva identidad y la ejecución conserva la zona capturada.
        await using (var settings = fixture.CreateContext())
        {
            var zone = await settings.SystemParameters.SingleAsync(row => row.Key == SystemTimeZoneParameter.Key);
            zone.Value = "America/Argentina/Buenos_Aires"; await settings.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Accepted, await fixture.SendAsync(HttpMethod.Post, "/api/reports/views", JsonSerializer.Serialize(request, Json)));

        await using var work = fixture.CreateContext();
        var workerQueue = new ExecutionQueueService(work);
        const string workerName = "worker-prueba-vistas";
        var claimed = await workerQueue.ClaimNextAsync(workerName, TimeSpan.FromMinutes(2));
        Assert.NotNull(claimed);
        Assert.Equal(request.RequestId, claimed.PublicId);
        await using var provider = new ServiceCollection()
            .AddScoped<SataxisDbContext>(_ => fixture.CreateContext())
            .AddScoped<IExecutionQueueService>(scope => new ExecutionQueueService(scope.GetRequiredService<SataxisDbContext>()))
            .BuildServiceProvider();
        await using (var runtime = new ExecutionQueueJobRuntime(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExecutionQueueJobRuntime>.Instance, claimed.Id, workerName, TimeSpan.FromMinutes(2), 4, 1, CancellationToken.None))
        {
            await runtime.StartAsync(CancellationToken.None);
            var handler = new ReportGenerationQueueJobHandler(new ReportService(work));
            var context = new ExecutionQueueJobContext(claimed, QueuePayload.Parse(claimed.PayloadJson), runtime);
            var result = await handler.HandleAsync(context, runtime.Token);
            await using var completion = fixture.CreateContext();
            var finished = await new ExecutionQueueService(completion).CompleteOwnedByInternalIdAsync(claimed.Id, workerName,
                new(true, JsonSerializer.Serialize(result, Json)) { ExpectedAttempt = claimed.Attempts });
            Assert.Equal("Completed", finished!.Status);
        }

        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Get, $"/api/reports/views/{request.RequestId:D}", ""));
        var completed = JsonSerializer.Deserialize<ReportViewResult>(fixture.LastResponseBody, Json)!;
        Assert.Equal("Completed", completed.Status);
        Assert.Equal(1, completed.Page!.Page);
        Assert.Equal(200, completed.Page.PageSize);
        Assert.Equal("UTC", completed.Page.TimeZone);
        Assert.Empty(completed.Page.Items);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ReportRuns.AsNoTracking().ToListAsync());
        Assert.Empty(await verify.NotificationOccurrences.AsNoTracking().ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task RegistrationKeepsOwnerIdempotencyQuotasAndResultPrivacy()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var owner = await SeedAsync(db);
        var actor = new Actor(owner);
        var queue = new ExecutionQueueService(db, actor);
        var views = new ReportService(db, currentSysUser: actor, queue: queue);
        await Assert.ThrowsAsync<ArgumentException>(() => queue.EnqueueAsync(new(ExecutionQueueTypes.ReportGeneration,
            RequestSource: ReportViewContracts.RequestSource)));
        var request = new ReportViewRequest(Guid.NewGuid(), new("PLATFORM_CHANGE_EVIDENCE",
            FiltersJson: """{"customReportName":"Título privado de prueba","selectedColumns":"fecha"}"""));
        Assert.Equal("Queued", (await views.RequestViewAsync(request)).Status);
        Assert.True(await views.HasPendingViewAsync(1));
        Assert.Equal("Queued", (await views.RequestViewAsync(request)).Status);
        Assert.Equal(1, await db.ExecutionQueueItems.CountAsync());
        await Assert.ThrowsAsync<ArgumentException>(() => views.RequestViewAsync(request with { Query = request.Query with { Page = 2 } }));
        var pending = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            var id = Guid.NewGuid(); pending.Add(id);
            await views.RequestViewAsync(request with { RequestId = id });
        }
        await Assert.ThrowsAsync<ReportViewCapacityException>(() => views.RequestViewAsync(request with { RequestId = Guid.NewGuid() }));
        await views.CancelViewAsync(pending[0]);
        Assert.Equal("Cancelled", (await views.FindViewAsync(pending[0]))!.Status);

        await db.ExecutionQueueItems.Where(x => x.PublicId == request.RequestId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, ExecutionQueueStatuses.Running));
        db.ChangeTracker.Clear();
        Assert.False(await views.HasPendingViewAsync(1));
        Assert.True(await views.HasPendingViewAsync(2));
        var page = await new ReportService(db).GenerateViewAsync(request.RequestId);
        var internalId = await db.ExecutionQueueItems.Where(x => x.PublicId == request.RequestId).Select(x => x.Id).SingleAsync();
        await queue.CompleteByInternalIdAsync(internalId, new(true, JsonSerializer.Serialize(new { page }, Json)));
        var result = await views.FindViewAsync(request.RequestId);
        Assert.Equal("Completed", result!.Status);
        Assert.Equal("Título privado de prueba", result.Page!.Title);
        Assert.Empty(result.Page.Items);
        Assert.Empty(await db.ReportRuns.AsNoTracking().ToListAsync());
        Assert.Empty(await db.NotificationOccurrences.AsNoTracking().ToListAsync());
        var details = await queue.GetAsync(request.RequestId);
        using var publicQueue = JsonDocument.Parse(JsonSerializer.Serialize(details, Json));
        Assert.Equal("{}", publicQueue.RootElement.GetProperty("payloadJson").GetString());
        Assert.Equal("{}", publicQueue.RootElement.GetProperty("resultJson").GetString());
        Assert.DoesNotContain(await db.ExecutionQueueItemLogs.Select(x => x.DetailsJson).ToListAsync(), x => x.Contains("privado", StringComparison.OrdinalIgnoreCase));

        await db.ExecutionQueueItems.Where(x => x.PublicId == request.RequestId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.FinishedAt, DateTimeOffset.UtcNow.AddMinutes(-6)));
        Assert.Equal("Expired", (await views.FindViewAsync(request.RequestId))!.Status);
        await views.RequestViewAsync(request with { RequestId = Guid.NewGuid() });
        await using var verify = fixture.CreateContext();
        Assert.Equal("{}", await verify.ExecutionQueueItems.Where(x => x.PublicId == request.RequestId).Select(x => x.ResultJson).SingleAsync());
        Assert.Equal("{}", await verify.ExecutionQueueItems.Where(x => x.PublicId == request.RequestId).Select(x => x.PayloadJson).SingleAsync());
        Assert.Equal("Expired", (await views.RequestViewAsync(request)).Status);

        var other = new SysUser { Username = "report-view-other", Email = "report-view-other@example.test", IsActive = true };
        db.Add(other); await db.SaveChangesAsync();
        db.AddRange(Enumerable.Range(0, ReportViewContracts.MaximumRetainedPages - 3).Select(_ => new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.ReportGeneration, QueueName = ExecutionQueueNames.ReportViews,
            RequestSource = ReportViewContracts.RequestSource, RequestedBySysUserId = other.Id,
            Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow,
            PayloadJson = "{}", ResultJson = "{\"page\":{}}"
        }));
        await db.SaveChangesAsync();
        // El TTL de un resultado terminado se cuenta desde FinishedAt, no CreatedAt.
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE sataxis.ExecutionQueueItem SET ResultJson=CONCAT(N'{{\"page\":{{\"title\":\"',REPLICATE(CONVERT(nvarchar(max),N'q'),2500000),N'\"}}}}') WHERE Id=(SELECT MAX(Id) FROM sataxis.ExecutionQueueItem WHERE RequestedBySysUserId={other.Id})");
        using (ReportReadBudget.Begin())
        {
            var metadata = await queue.ListAsync(new(1, 200));
            Assert.All(metadata.Items.Where(item => item.RequestSource == ReportViewContracts.RequestSource), item =>
            {
                Assert.Equal("{}", item.PayloadJson);
                Assert.Equal("{}", item.ResultJson);
            });
        }
        await db.ExecutionQueueItems.Where(item => item.RequestedBySysUserId == other.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-6)));
        await Assert.ThrowsAsync<ReportViewCapacityException>(() => views.RequestViewAsync(request with { RequestId = Guid.NewGuid() }));
        await views.CancelViewAsync(pending[1]);
        Assert.Equal("Queued", (await views.RequestViewAsync(request with { RequestId = Guid.NewGuid() })).Status);
        await db.ExecutionQueueItems.Where(item => item.RequestedBySysUserId == other.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.FinishedAt, DateTimeOffset.UtcNow.AddMinutes(-6)));
        await views.RemoveExpiredViewsAsync();
        Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.RequestedBySysUserId == other.Id && item.ResultJson != "{}"));
        Assert.Equal("Queued", (await views.RequestViewAsync(request with { RequestId = Guid.NewGuid() })).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ConcurrentDuplicateRegistrationsProduceOneViewJob()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        SysUser owner;
        await using (var seed = fixture.CreateContext()) owner = await SeedAsync(seed);
        var request = new ReportViewRequest(Guid.NewGuid(), new("PLATFORM_CHANGE_EVIDENCE"));
        using var ready = new CountdownEvent(2);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<ReportViewResult> Register()
        {
            await using var db = fixture.CreateContext();
            var actor = new Actor(owner);
            var service = new ReportService(db, currentSysUser: actor, queue: new ExecutionQueueService(db, actor));
            ready.Signal(); await start.Task;
            return await service.RequestViewAsync(request);
        }
        var first = Register(); var second = Register();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(5))); start.SetResult();
        var results = await Task.WhenAll(first, second);
        Assert.All(results, result => Assert.Equal(request.RequestId, result.RequestId));
        await using var verify = fixture.CreateContext();
        Assert.Equal(1, await verify.ExecutionQueueItems.CountAsync(x => x.PublicId == request.RequestId));
        Assert.Equal(1, await verify.ExecutionQueueItemLogs.CountAsync());
    }

    private static async Task<SysUser> SeedAsync(SataxisDbContext db)
    {
        var owner = new SysUser { Username = "report-view-sql", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(owner, role, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = owner.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        return owner;
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba";
        public string CorrelationId => "Prueba";
        public string RequestPath => "/api/reports/views";
        public string HttpMethod => "POST";
    }
}
