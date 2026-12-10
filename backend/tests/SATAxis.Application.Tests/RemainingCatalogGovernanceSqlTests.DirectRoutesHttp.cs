using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectModelChangeMatrixCatalogsAndSoDRulesUseTheirHttpAliases(bool legacyDelete)
    {
        const string reason = "Validar el catálogo por HTTP";
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        SysUser requester = null!;
        await using var fixture = new PartialUpdateSqlFixture
        {
            AdditionalControllers = [typeof(SoDRulesController)],
            TestOnlyControllers = [typeof(MatrixGroupsController), typeof(MatrixTemplatesController)],
            ConfigureServices = services =>
            {
                services.AddHttpContextAccessor();
                services.AddTransient(provider =>
                {
                    var db = provider.GetRequiredService<SataxisDbContext>();
                    var audit = PartialUpdateSqlFixture.Audit(db);
                    var boundary = new MatrixPublicBoundaryService(db);
                    var service = new MatrixTemplateApplicationService(db, boundary, Tasks(provider, db), audit);
                    return new MatrixTemplatesController(new CrudService<MatrixTemplate>(db, audit), service, boundary, null!);
                });
                services.AddTransient(provider =>
                {
                    var db = provider.GetRequiredService<SataxisDbContext>();
                    var audit = PartialUpdateSqlFixture.Audit(db);
                    var lifecycle = new SoDRuleLifecycleService(db, Tasks(provider, db), audit);
                    return new SoDRulesController(new CrudService<SoDRule>(db, audit), new AccessCatalogPublicBoundaryService(db), lifecycle, null!, null!);
                });
            }
        };
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var seed = await SeedAsync(setup);
        requester = seed.Requester;
        foreach (var policy in await setup.ActionGovernancePolicies.ToArrayAsync())
        {
            policy.RequiredApprovalCount = 0;
            policy.ApprovalLevels = [];
        }
        await setup.SaveChangesAsync();
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var audit = PartialUpdateSqlFixture.Audit(db);
            return new MatrixGroupsController(new CrudService<MatrixGroup>(db, audit),
                new MatrixGroupManagementService(db, Tasks(provider, db), audit), null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);

        const string groups = "/api/matrixgroups";
        var group = await Send<MatrixGroupResponse>(HttpMethod.Post, groups, new { name = "Grupo HTTP", description = "Conservar", operationReason = reason });
        var groupRoute = $"{groups}/{group.Id:D}";
        group = await Send<MatrixGroupResponse>(HttpMethod.Put, groupRoute, Edited(PutMatrixGroupRequest.From(group), "name", "Grupo PUT"));
        group = await Send<MatrixGroupResponse>(HttpMethod.Post, groupRoute + "/update", Edited(PutMatrixGroupRequest.From(group), "name", "Grupo POST"));
        group = await Send<MatrixGroupResponse>(HttpMethod.Patch, groupRoute, new { rowVersion = group.RowVersion, changes = new { name = "Grupo PATCH" }, operationReason = reason });
        Assert.Equal("Grupo PATCH", group.Name);
        Assert.Equal("Conservar", group.Description);

        const string templates = "/api/matrixtemplates";
        var template = await Send<MatrixTemplateResponse>(HttpMethod.Post, templates, new SaveMatrixTemplateRequest("HTTP-PLANTILLA", "Plantilla HTTP", "Conservar", "ByUser", null, null)
            { Fields = [new("cuenta", "Cuenta", "Text", true, 1, "")], OperationReason = reason });
        var templateRoute = $"{templates}/{template.Id:D}";
        template = await Send<MatrixTemplateResponse>(HttpMethod.Put, templateRoute, Edited(PutMatrixTemplateRequest.From(template), "name", "Plantilla PUT"));
        template = await Send<MatrixTemplateResponse>(HttpMethod.Patch, templateRoute,
            new { rowVersion = template.RowVersion, changes = new { name = "Plantilla PATCH" }, operationReason = reason });
        Assert.Equal("Plantilla PATCH", template.Name);
        Assert.Equal("cuenta", Assert.Single(template.Fields).InternalName);

        const string rules = "/api/sodrules";
        var rule = await Send<SoDRuleResponse>(HttpMethod.Post, rules, RuleRequest(seed.First, seed.Second));
        var ruleRoute = $"{rules}/{rule.Id:D}";
        rule = await Send<SoDRuleResponse>(HttpMethod.Put, ruleRoute, Edited(PutSoDRuleRequest.From(rule), "name", "Regla PUT"));
        rule = await Send<SoDRuleResponse>(HttpMethod.Post, ruleRoute + "/update", Edited(PutSoDRuleRequest.From(rule), "name", "Regla POST"));
        rule = await Send<SoDRuleResponse>(HttpMethod.Patch, ruleRoute, new { rowVersion = rule.RowVersion, changes = new { status = "Inactive" }, operationReason = reason });
        Assert.Equal("Inactive", rule.Status);
        rule = await Send<SoDRuleResponse>(HttpMethod.Patch, ruleRoute, new { rowVersion = rule.RowVersion, changes = new { status = "Active" }, operationReason = reason });
        Assert.Equal("Active", rule.Status);
        Assert.Equal(seed.First.PublicId, rule.FirstTechnicalRoleId);
        Assert.Equal(seed.Second.PublicId, rule.SecondTechnicalRoleId);

        var method = legacyDelete ? HttpMethod.Post : HttpMethod.Delete;
        var suffix = legacyDelete ? "/delete" : "";
        await Delete(method, groupRoute + suffix);
        await Delete(HttpMethod.Delete, templateRoute);
        await Delete(method, ruleRoute + suffix);
        Assert.True(await setup.MatrixGroups.IgnoreQueryFilters().AnyAsync(x => x.PublicId == group.Id && x.IsDeleted));
        Assert.True(await setup.MatrixTemplateFields.IgnoreQueryFilters().AnyAsync(x => x.InternalName == "cuenta" && x.IsDeleted));
        Assert.True(await setup.SoDRules.IgnoreQueryFilters().AnyAsync(x => x.PublicId == rule.Id && x.IsDeleted));
        Assert.Equal(15, await setup.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.Applied
            && x.Snapshot.EffectiveJson != null && x.ExecutionQueueItemId == null));
        Assert.Equal(15, await setup.ModelChangeAttempts.CountAsync(x => x.Result == "Applied" && x.Executor == "Api"));
        Assert.False(await setup.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));

        AccessChangeTaskApplicationService Tasks(IServiceProvider provider, SataxisDbContext db)
        {
            var http = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var actor = new LocalModelChangeTestActor(requester) { ModelSubmissionKey = http.ModelSubmissionKey };
            return new(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
        }
        JsonObject Edited<T>(T request, string property, string value)
        {
            var body = JsonSerializer.SerializeToNode(request, json)!.AsObject();
            body[property] = value;
            body["operationReason"] = reason;
            return body;
        }
        async Task<T> Send<T>(HttpMethod method, string route, object body)
        {
            var status = await fixture.SendAsync(method, route, JsonSerializer.Serialize(body, json));
            Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Created, $"{method} {route} devolvió {(int)status}. {fixture.LastResponseBody}");
            return JsonSerializer.Deserialize<T>(fixture.LastResponseBody, json)!;
        }
        async Task Delete(HttpMethod method, string route)
        {
            var status = await fixture.SendAsync(method, route, JsonSerializer.Serialize(new { operationReason = reason }, json));
            Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Accepted or HttpStatusCode.NoContent, $"{method} {route} devolvió {(int)status}. {fixture.LastResponseBody}");
        }
    }
}
