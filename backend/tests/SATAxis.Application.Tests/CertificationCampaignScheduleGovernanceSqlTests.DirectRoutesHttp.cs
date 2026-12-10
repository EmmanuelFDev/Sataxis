using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeCampaignHttpDraftRoutesKeepSourceAndDoNotSchedule()
    {
        SysUser requester = null!;
        const string reason = "Comprobar la gestión del borrador por HTTP";
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        await using var fixture = new PartialUpdateSqlFixture
        {
            AdditionalControllers = [typeof(CertificationCampaignOperationsController)],
            ConfigureServices = services =>
            {
                services.AddHttpContextAccessor();
                services.AddTransient(provider =>
                {
                    var db = provider.GetRequiredService<SataxisDbContext>();
                    var audit = PartialUpdateSqlFixture.Audit(db);
                    var actor = User(provider);
                    var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
                    var campaigns = new CertificationCampaignApplicationService(db, null!, audit, null!, null!, actor, tasks: tasks);
                    return new CertificationCampaignOperationsController(campaigns, new ExecutionQueueService(db, actor));
                });
            }
        };
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var seed = await SeedAsync(setup, immediate: true);
        requester = seed.Requester;
        await CertificationDraftTestData.AddPermissionAsync(setup);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var actor = User(provider);
            var audit = PartialUpdateSqlFixture.Audit(db);
            var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
            var service = new CertificationWorkbenchApplicationService(new EfApplicationDataSession(db), new AgileGovernanceStore(db),
                new ExecutionQueueService(db, actor), resolver, new EffectiveAccessCalculationService(db), actor, audit,
                tasks: new AccessChangeTaskApplicationService(db, actor, audit: audit));
            return new CertificationWorkbenchController(service, resolver);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);

        const string workbench = "/api/certificationworkbench";
        var scope = CertificationDraftTestData.Scope();
        var created = await SendAsync(HttpMethod.Post, workbench + "/draft", new
        {
            requestId = Guid.NewGuid(), scopeDefinition = scope, campaignName = "Borrador HTTP",
            description = "Descripción inicial", ownerPersonId = seed.Owner.PublicId, operationReason = reason
        });
        var campaignId = created.GetProperty("campaign").GetProperty("id").GetGuid();
        var route = $"{workbench}/campaigns/{campaignId:D}";
        var before = await ReadAsync(campaignId);
        await SendAsync(HttpMethod.Put, route + "/draft", new PutCertificationCampaignDraftRequest
        {
            ScopeDefinition = scope, CampaignName = "Borrador PUT", Description = "Descripción PUT",
            OwnerPersonId = seed.Owner.PublicId, RowVersion = before.RowVersion, OperationReason = reason
        });
        var edited = await ReadAsync(campaignId);
        Assert.Equal("Borrador PUT", edited.Name);
        var stale = JsonSerializer.Serialize(new { rowVersion = before.RowVersion, changes = new { campaignName = "Obsoleto" }, operationReason = reason }, json);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route + "/draft", stale));
        await SendAsync(HttpMethod.Patch, route + "/draft",
            new { rowVersion = edited.RowVersion, changes = new { campaignName = "Borrador PATCH" }, operationReason = reason });
        var source = await ReadAsync(campaignId);
        Assert.Equal("Borrador PATCH", source.Name);
        Assert.Equal("Descripción PUT", source.Description);

        var clone = await SendAsync(HttpMethod.Post, route + "/clone", new
        {
            requestId = Guid.NewGuid(), scopeDefinition = scope, campaignName = "Copia HTTP",
            ownerPersonId = seed.Owner.PublicId, rowVersion = source.RowVersion, operationReason = reason
        });
        var copied = await ReadAsync(clone.GetProperty("campaign").GetProperty("id").GetGuid());
        Assert.Equal(source.Id, copied.SourceCertificationCampaignId);
        Assert.Equal(CertificationCampaignStatuses.Draft, copied.Status);
        var deletion = JsonSerializer.Serialize(new { operationReason = reason }, json);
        var status = await fixture.SendAsync(HttpMethod.Delete, $"/api/certificationcampaigns/{copied.PublicId:D}", deletion);
        Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Accepted or HttpStatusCode.NoContent, fixture.LastResponseBody);
        Assert.True((await ReadAsync(copied.PublicId)).IsDeleted);
        Assert.Equal(source.RowVersion, (await ReadAsync(campaignId)).RowVersion);
        Assert.Empty(await setup.CertificationCampaignRuns.AsNoTracking().ToListAsync());
        Assert.Equal(5, await setup.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.Applied
            && x.ExecutionQueueItemId == null && x.Snapshot.EffectiveJson != null));
        Assert.Equal(5, await setup.ModelChangeAttempts.CountAsync(x => x.Result == "Applied" && x.Executor == "Api"));
        Assert.False(await setup.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));

        LocalModelChangeTestActor User(IServiceProvider provider)
        {
            var http = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            return new(requester) { ModelSubmissionKey = http.ModelSubmissionKey };
        }
        Task<CertificationCampaign> ReadAsync(Guid id) => setup.CertificationCampaigns.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.PublicId == id);
        async Task<JsonElement> SendAsync(HttpMethod method, string address, object body)
        {
            var result = await fixture.SendAsync(method, address, JsonSerializer.Serialize(body, json));
            Assert.True(result is HttpStatusCode.OK or HttpStatusCode.Created, fixture.LastResponseBody);
            using var document = JsonDocument.Parse(fixture.LastResponseBody);
            return document.RootElement.Clone();
        }
    }
}
