using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task DirectModelChangePolicyHttpRoutesKeepAccessTransitionsOnWorker(bool action, bool legacyDelete)
    {
        const string reason = "Validar rutas de política por HTTP";
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        SysUser requester = null!;
        await using var fixture = new PartialUpdateSqlFixture
        {
            AdditionalControllers = [typeof(AccessGovernancePoliciesController)],
            ConfigureServices = services =>
            {
                services.AddHttpContextAccessor();
                services.AddScoped<IUserNotificationCenterService>(provider =>
                    new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), new Actor(requester)));
                services.AddTransient(provider =>
                {
                    var db = provider.GetRequiredService<SataxisDbContext>();
                    var audit = PartialUpdateSqlFixture.Audit(db);
                    var crud = new CrudService<AccessGovernancePolicy>(db, audit);
                    var access = new AccessGovernancePolicyService(db, crud, audit: audit);
                    var models = new GovernancePolicyModelService(db, Tasks(provider, db), access, access, audit);
                    return new AccessGovernancePoliciesController(crud, null!, access, new AccessCatalogPublicBoundaryService(db), models);
                });
            }
        };
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var seed = await SeedAsync(setup);
        requester = seed.Requester;
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var tasks = Tasks(provider, db);
            var access = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
            return new AccessChangeTasksController(tasks, null!, policyModel: new GovernancePolicyModelService(db, tasks, access, access, audit));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);

        var collection = action ? "/api/accesschangetasks/actiongovernance/policies" : "/api/accessgovernancepolicies";
        var code = action ? "CM-HTTP" : "PA-HTTP";
        object body = action
            ? new SaveActionGovernancePolicyRequest(code, "Política inicial", nameof(Person), "Delete", "Immediate", 0, "Active") { OperationReason = reason }
            : new SaveAccessGovernancePolicyRequest(code, "Política inicial", 1, false, true, true, "", null, null, "", "", seed.First.PublicId,
                null, "Inactive", ApprovalLevels: [new() { UserId = seed.Approver.PublicId }]) { OperationReason = reason };
        var created = await Send(HttpMethod.Post, collection, body);
        var id = created["id"]!.GetValue<Guid>();
        var route = $"{collection}/{id:D}";
        Assert.Equal("Applied", created["governedTask"]!["applicationStatus"]!.GetValue<string>());

        var put = action
            ? ActionPut(created.Deserialize<ActionGovernancePolicyDto>(json)!)
            : JsonSerializer.SerializeToNode(PutAccessGovernancePolicyRequest.From(created.Deserialize<AccessGovernancePolicyResponse>(json)!), json)!.AsObject();
        put["name"] = "Política PUT";
        put["operationReason"] = reason;
        var replaced = await Send(HttpMethod.Put, route, put);
        Assert.Equal("Política PUT", replaced["name"]!.GetValue<string>());
        var edited = await Send(HttpMethod.Patch, route, new
        {
            rowVersion = replaced["rowVersion"]!.GetValue<string>(), changes = new { name = "Política PATCH" }, operationReason = reason
        });
        Assert.Equal("Política PATCH", edited["name"]!.GetValue<string>());

        if (action)
        {
            foreach (var status in new[] { "Inactive", "Active" })
            {
                edited = await ChangeStatus(route, edited["rowVersion"]!.GetValue<string>(), status);
                Assert.Equal(status, edited["status"]!.GetValue<string>());
                Assert.Equal("Applied", edited["governedTask"]!["applicationStatus"]!.GetValue<string>());
            }
        }
        else
        {
            var replacement = JsonSerializer.SerializeToNode(PutAccessGovernancePolicyRequest.From(edited.Deserialize<AccessGovernancePolicyResponse>(json)!), json)!.AsObject();
            replacement["name"] = "Política POST";
            replacement["operationReason"] = reason;
            var historic = await Send(HttpMethod.Post, route + "/update", replacement);
            Assert.Equal("Política POST", historic["name"]!.GetValue<string>());
        }

        var deleted = await Send(legacyDelete ? HttpMethod.Post : HttpMethod.Delete, legacyDelete ? route + "/delete" : route, new { operationReason = reason });
        if (action)
        {
            Assert.Equal("Applied", deleted["applicationStatus"]!.GetValue<string>());
            Assert.True(await setup.ActionGovernancePolicies.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && x.IsDeleted));
            Assert.False(await setup.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        }
        else
        {
            Assert.False(await setup.AccessGovernancePolicies.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && x.IsDeleted));
            var job = await setup.ExecutionQueueItems.SingleAsync(x => x.JobType != ExecutionQueueTypes.Notification);
            Assert.Equal(ExecutionOperationTypes.Delete, job.OperationType);
            Assert.Equal(nameof(AccessGovernancePolicy), job.EntityType);
            Assert.Equal(job.PublicId, deleted["id"]!.GetValue<Guid>());

            foreach (var (before, after, operation) in new[]
            {
                ("Inactive", "Active", ExecutionOperationTypes.Activate),
                ("Active", "Inactive", ExecutionOperationTypes.Deactivate)
            })
            {
                var policy = new AccessGovernancePolicy
                {
                    Code = "ESTADO-" + before,
                    Name = "Cambio de vigencia",
                    Status = before,
                    TechnicalRoleId = seed.Second.Id,
                    RequiredApprovalCount = 1,
                    ApprovalLevels = [new() { UserId = seed.Approver.PublicId }]
                };
                await new AccessGovernancePolicyService(setup).NormalizeDefinitionAsync(policy, null, default);
                setup.AccessGovernancePolicies.Add(policy);
                await setup.SaveChangesAsync();
                var pending = await ChangeStatus($"{collection}/{policy.PublicId:D}", Convert.ToBase64String(policy.RowVersion), after);
                Assert.Equal(before, pending["status"]!.GetValue<string>());
                var transitionJob = await setup.ExecutionQueueItems.SingleAsync(x => x.EntityId == policy.Id
                    && x.EntityType == nameof(AccessGovernancePolicy) && x.JobType != ExecutionQueueTypes.Notification);
                Assert.Equal(operation, transitionJob.OperationType);
                Assert.Equal(transitionJob.PublicId, pending["governedTask"]!["id"]!.GetValue<Guid>());
                Assert.Equal(before, await setup.AccessGovernancePolicies.Where(x => x.Id == policy.Id).Select(x => x.Status).SingleAsync());
            }
        }
        Assert.Equal(action ? 6 : 4, await setup.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.Applied
            && x.ExecutionQueueItemId == null && x.Snapshot.EffectiveJson != null));

        AccessChangeTaskApplicationService Tasks(IServiceProvider provider, SataxisDbContext db)
        {
            var http = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var actor = new LocalModelChangeTestActor(requester) { ModelSubmissionKey = http.ModelSubmissionKey };
            return new(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
        }
        JsonObject ActionPut(ActionGovernancePolicyDto policy) => JsonSerializer.SerializeToNode(new PutActionGovernancePolicyRequest
        {
            Code = policy.Code, Name = policy.Name, EntityType = policy.EntityType, OperationTypes = policy.OperationTypes,
            ApprovalLevels = policy.ApprovalLevels, Flows = policy.Flows, OperationReasonMode = policy.OperationReasonMode,
            RequiredApprovalCount = policy.RequiredApprovalCount, Status = policy.Status, RowVersion = policy.RowVersion
        }, json)!.AsObject();
        Task<JsonObject> ChangeStatus(string target, string rowVersion, string status) =>
            Send(HttpMethod.Patch, target, new { rowVersion, changes = new { status }, operationReason = reason });

        async Task<JsonObject> Send(HttpMethod method, string target, object request)
        {
            var status = await fixture.SendAsync(method, target, JsonSerializer.Serialize(request, json));
            Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Created or HttpStatusCode.Accepted,
                $"{method} {target} devolvió {(int)status}. {fixture.LastResponseBody}");
            return JsonNode.Parse(fixture.LastResponseBody)!.AsObject();
        }
    }
}
