using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeHttpUsesApiWithManualDispatchAndNoWorker()
    {
        var notifier = GovernedOperationsRealtimeNotifierTests.Capture(out var messages);
        var concurrentPosts = new ConcurrentPostGate();
        var abortNextResponse = false;
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureApplication = app => app.Use(async (http, next) =>
            {
                if (!abortNextResponse)
                {
                    await next(http);
                    return;
                }

                abortNextResponse = false;
                var originalBody = http.Response.Body;
                await using var buffer = new MemoryStream();
                http.Response.Body = buffer;
                try
                {
                    await next(http);
                    Assert.Equal(StatusCodes.Status201Created, http.Response.StatusCode);
                    Assert.False(http.Response.HasStarted);
                    http.Abort();
                }
                finally { http.Response.Body = originalBody; }
            }),
            ConfigureServices = services =>
            {
                services.AddHttpContextAccessor();
                services.AddSingleton(notifier);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options =>
                {
                    options.Filters.Add<ModelSubmissionFilter>();
                    options.Filters.Add(concurrentPosts);
                });
                services.AddScoped<IAccessChangeTaskApplicationService>(provider => new AccessChangeTaskApplicationService(
                    provider.GetRequiredService<SataxisDbContext>(),
                    new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>())));
            },
            ApplyPublicIdentifierResponseFilter = true
        };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: false);
        data.Requester.Username = "prueba-local";
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        await queue.GetSettingsAsync();
        db.SystemParameters.Add(new SystemParameter { Key = "ExecutionQueuePaused", Value = "true" });
        (await db.SystemParameters.SingleAsync(x => x.Key == "ExecutionQueueEnabledQueues")).Value = ExecutionQueueNames.Notifications;
        await db.SaveChangesAsync();
        var worker = await queue.GetSettingsAsync();
        Assert.True(worker.Paused);
        Assert.Equal(ExecutionQueueNames.Notifications, Assert.Single(worker.Queues.Where(x => x.Enabled)).QueueName);
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            var actor = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var audit = new AuditWriter(context, actor, NullLogger<AuditWriter>.Instance);
            var tasks = new AccessChangeTaskApplicationService(context, actor, audit: audit);
            var crud = new CrudService<BusinessProcess>(context, audit);
            var boundary = new RelationshipPublicBoundaryService(context);
            return new BusinessProcessesController(crud, null!, new FormalOrganizationLifecycleService(context, audit, boundary, tasks),
                boundary, null!, new BusinessProcessModelService(context, crud, boundary, tasks, audit));
        });
        const string url = "/api/businessprocesses";
        var input = new SaveBusinessProcessRequest(data.Company.PublicId, "VENTAS", "Ventas Norte", "", "Active")
            { OperationReason = "Alta local por HTTP" };
        var key = Guid.NewGuid();
        fixture.Client.DefaultRequestHeaders.Add("Idempotency-Key", key.ToString("D"));
        using var denied = await fixture.Client.PostAsJsonAsync(url, input);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Empty(await db.ModelChangeRequests.ToArrayAsync());
        fixture.SetRole(SysRoleCodes.IamAdministrator);
        using var response = await fixture.Client.PostAsJsonAsync(url, input);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, body);
        using var json = JsonDocument.Parse(body);
        var receipt = json.RootElement.GetProperty("governedTask");
        Assert.Equal("Api", receipt.GetProperty("executor").GetString());
        Assert.Equal("Applied", receipt.GetProperty("applicationStatus").GetString());
        Assert.Equal(key.ToString("D"), Assert.Single(response.Headers.GetValues("Idempotency-Key")));
        var request = await db.ModelChangeRequests.SingleAsync();
        Assert.Equal(key, request.SubmissionKey);
        Assert.Equal(receipt.GetProperty("id").GetGuid(), request.PublicId);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        Assert.False((await db.BusinessProcesses.SingleAsync(x => x.Id == request.EntityId)).CreationPending);
        Assert.DoesNotContain("applicationCheckpoint", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("submissionKey", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("submissionProof", body, StringComparison.OrdinalIgnoreCase);
        using var replay = await fixture.Client.PostAsJsonAsync(url, input);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotency-Replayed")));
        var confirmation = await replay.Content.ReadFromJsonAsync<ModelSubmissionReceipt>();
        Assert.Equal(request.PublicId, confirmation!.Id);
        Assert.Equal("Applied", confirmation.ApplicationStatus);
        Assert.Null(confirmation.Proof);
        using var other = await fixture.Client.PostAsJsonAsync(url, input with { Code = "OTRO" });
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        Assert.Single(await db.ModelChangeRequests.AsNoTracking().ToArrayAsync());
        Assert.Single(await db.ModelChangeAttempts.AsNoTracking().ToArrayAsync());
        Assert.False(await db.BusinessProcesses.AnyAsync(x => x.Code == "OTRO"));
        var delta = Assert.IsType<GovernedOperationsDeltaDto>(Assert.Single(Assert.Single(messages).Arguments));
        Assert.Equal(new[] { "AccessChangeTask", "BusinessProcess" }, delta.Changes.Select(x => x.EntityType).Order());
        Assert.All(delta.Changes, change =>
        {
            Assert.Equal(GovernedOperationRealtimeChangeKinds.ListComposition, change.ChangeKind);
            Assert.Null(change.EntityId);
        });

        fixture.Client.DefaultRequestHeaders.Remove("Idempotency-Key");
        using var withoutHeader = await fixture.Client.PostAsJsonAsync(url, input with { Code = "NUEVO", Name = "Otra solicitud" });
        Assert.Equal(HttpStatusCode.Created, withoutHeader.StatusCode);
        Assert.Equal(2, messages.Count);
        Assert.Equal(2, await db.ModelChangeRequests.CountAsync());

        var createdId = json.RootElement.GetProperty("id").GetGuid();
        var createdVersion = json.RootElement.GetProperty("rowVersion").GetString();
        using var noChange = await fixture.Client.PatchAsJsonAsync($"{url}/{createdId:D}", new
        {
            rowVersion = createdVersion, changes = new { name = input.Name }
        });
        Assert.Equal(HttpStatusCode.OK, noChange.StatusCode);
        var unchanged = Assert.IsType<BusinessProcessResponse>(await noChange.Content.ReadFromJsonAsync<BusinessProcessResponse>());
        Assert.Null(unchanged.GovernedTask);
        Assert.Equal(input.Name, unchanged.Name);
        Assert.Equal(createdVersion, Convert.ToBase64String(unchanged.RowVersion));
        Assert.Equal(2, messages.Count);
        Assert.Equal(2, await db.ModelChangeRequests.CountAsync());

        fixture.Client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        concurrentPosts.Enabled = true;
        var sameInput = input with { Code = "CONCURRENTE", Name = "Un solo envío" };
        var concurrent = await Task.WhenAll(
            fixture.Client.PostAsJsonAsync(url, sameInput),
            fixture.Client.PostAsJsonAsync(url, sameInput));
        Assert.Equal(1, concurrent.Count(item => item.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, concurrent.Count(item => item.StatusCode == HttpStatusCode.OK));
        using var recorded = concurrent.Single(item => item.StatusCode == HttpStatusCode.Created);
        using var repeated = concurrent.Single(item => item.StatusCode == HttpStatusCode.OK);
        using var bodyOfRecorded = JsonDocument.Parse(await recorded.Content.ReadAsStringAsync());
        Assert.Equal(bodyOfRecorded.RootElement.GetProperty("governedTask").GetProperty("id").GetGuid(),
            (await repeated.Content.ReadFromJsonAsync<ModelSubmissionReceipt>())!.Id);
        Assert.Equal("true", Assert.Single(repeated.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal(3, messages.Count);
        Assert.Equal(3, await db.ModelChangeRequests.CountAsync());
        Assert.Equal(3, await db.ModelChangeAttempts.CountAsync());
        Assert.Single(await db.BusinessProcesses.Where(x => x.Code == "CONCURRENTE").ToArrayAsync());

        concurrentPosts.Enabled = false;
        var interrupted = input with { Code = "CORTE-RESPUESTA", Name = "Aplicado, respuesta interrumpida" };
        var interruptedKey = Guid.NewGuid();
        fixture.Client.DefaultRequestHeaders.Remove("Idempotency-Key");
        fixture.Client.DefaultRequestHeaders.Add("Idempotency-Key", interruptedKey.ToString("D"));
        abortNextResponse = true;
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => fixture.Client.PostAsJsonAsync(url, interrupted));
        var committed = await db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.SubmissionKey == interruptedKey);
        Assert.Equal(ModelChangeRequestStatuses.Applied, committed.Status);
        using var recovered = await fixture.Client.PostAsJsonAsync(url, interrupted);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.Equal("true", Assert.Single(recovered.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal(committed.PublicId, (await recovered.Content.ReadFromJsonAsync<ModelSubmissionReceipt>())!.Id);
        Assert.Single(await db.ModelChangeAttempts.Where(x => x.ModelChangeRequestId == committed.Id).ToArrayAsync());
        Assert.Single(await db.BusinessProcesses.Where(x => x.Code == "CORTE-RESPUESTA").ToArrayAsync());
        Assert.Equal(4, messages.Count);
    }

    private sealed class ConcurrentPostGate : IAsyncActionFilter
    {
        private readonly TaskCompletionSource _bothEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _entered;
        internal bool Enabled { get; set; }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (Enabled)
            {
                if (Interlocked.Increment(ref _entered) == 2) _bothEntered.TrySetResult();
                await _bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(15), context.HttpContext.RequestAborted);
            }
            await next();
        }
    }
}
