using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UserHttpContractsAndPermissionsProtectTheCompleteGovernedDefinition() => VerifyHttpAsync("sysusers");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DisabledMatrixGroupControllerDoesNotExposeAdministrativeRoutes() => VerifyDisabledHttpAsync("matrixgroups",
        _ => new MatrixGroupsController(null!, null!, null!));
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DisabledMatrixTemplateControllerDoesNotExposeAdministrativeRoutes() => VerifyDisabledHttpAsync("matrixtemplates",
        _ => new MatrixTemplatesController(null!, null!, null!, null!));
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task SoDRuleHttpContractsAndPermissionsProtectTheCompleteGovernedDefinition() => VerifyHttpAsync("sodrules");

    private static async Task VerifyDisabledHttpAsync<TController>(string resource, Func<IServiceProvider, TController> factory)
        where TController : class
    {
        Assert.True(Attribute.IsDefined(typeof(TController), typeof(NonControllerAttribute)));
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await fixture.StartAsync(factory);
        var route = $"/api/{resource}/{Guid.NewGuid()}";
        foreach (var role in new[] { "", SysRoleCodes.Auditor, SysRoleCodes.SuperAdministrator })
        {
            if (role.Length > 0) fixture.SetRole(role);
            foreach (var method in new[] { HttpMethod.Get, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
                Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(method, route, "{}"));
            Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Post, $"/api/{resource}", "{}"));
        }
    }

    private static async Task VerifyHttpAsync(string resource)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, first, second) = await SeedAsync(db);
        Guid id; JsonObject body;
        if (resource == "sysusers")
        {
            var user = new SysUser { Username = "http", Email = "http@example.invalid", DisplayName = "Original", IsActive = true }; db.Add(user); await db.SaveChangesAsync(); id = user.PublicId;
            body = JsonSerializer.SerializeToNode(PutSysUserRequest.From((await Users(db, requester).GetSysUserAsync(id))!), GovernedJson)!.AsObject();
            await fixture.StartAsync(provider => new SysUsersController(Users(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>(), requester), null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>()));
        }
        else if (resource == "matrixgroups")
        {
            var group = new MatrixGroup { Code = "HTTP", Name = "Original", SortOrder = 3 }; db.Add(group); await db.SaveChangesAsync(); id = group.PublicId;
            body = JsonSerializer.SerializeToNode(PutMatrixGroupRequest.From(group), GovernedJson)!.AsObject();
            await fixture.StartAsync(provider => new MatrixGroupsController(null!, Groups(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>(), requester), null!, provider.GetRequiredService<IOptions<JsonOptions>>()));
        }
        else if (resource == "matrixtemplates")
        {
            var template = new MatrixTemplate { Code = "HTTP", Name = "Original", MatrixType = "ByUser" }; db.Add(template); await db.SaveChangesAsync(); id = template.PublicId;
            body = JsonSerializer.SerializeToNode(PutMatrixTemplateRequest.From((await Templates(db, requester).GetDefinitionAsync(id))!), GovernedJson)!.AsObject();
            await fixture.StartAsync(provider =>
            {
                var context = provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>();
                return new MatrixTemplatesController(null!, Templates(context, requester), new SATAxis.Infrastructure.Operations.MatrixPublicBoundaryService(context), null!, provider.GetRequiredService<IOptions<JsonOptions>>());
            });
        }
        else
        {
            var value = (await new SATAxis.Infrastructure.Operations.AccessCatalogPublicBoundaryService(db).ResolveAsync(RuleRequest(first, second))).Value!;
            value.Name = "Original"; db.Add(value); await db.SaveChangesAsync(); id = value.PublicId;
            body = JsonSerializer.SerializeToNode(PutSoDRuleRequest.From((await Rules(db, requester).GetDefinitionAsync(id))!), GovernedJson)!.AsObject();
            await fixture.StartAsync(provider =>
            {
                var context = provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>();
                return new SoDRulesController(null!, new SATAxis.Infrastructure.Operations.AccessCatalogPublicBoundaryService(context), Rules(context, requester), null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>());
            });
        }
        var route = $"/api/{resource}/{id}"; var name = resource == "sysusers" ? "displayName" : "name"; body[name] = "Propuesta HTTP";
        body["operationReason"] = "Justificación del cambio HTTP de prueba.";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Put, route, body.ToJsonString()));
        fixture.SetRole(SysRoleCodes.Auditor); Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, body.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var missing = body.DeepClone().AsObject(); missing.Remove(name);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, missing.ToJsonString()));
        var unknown = body.DeepClone().AsObject(); unknown["creationPending"] = false;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, unknown.ToJsonString()));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, new JsonObject
            { ["rowVersion"] = body["rowVersion"]!.DeepClone(), ["changes"] = new JsonObject { ["isDeleted"] = true } }.ToJsonString()));
        if (resource == "matrixtemplates")
        {
            var noFields = body.DeepClone().AsObject(); noFields.Remove("fields");
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, noFields.ToJsonString()));
        }
        if (resource == "sysusers")
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, new JsonObject
                { ["rowVersion"] = body["rowVersion"]!.DeepClone(), ["changes"] = new JsonObject { ["sysRoleIds"] = new JsonArray() } }.ToJsonString()));
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
        var status = await fixture.SendAsync(HttpMethod.Put, route, body.ToJsonString()); Assert.True(status == HttpStatusCode.OK, fixture.LastResponseBody);
        var response = JsonNode.Parse(fixture.LastResponseBody)!; Assert.NotNull(response["governedTask"]); Assert.Equal("Original", response[name]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, body.ToJsonString()));
        await using var verify = fixture.CreateContext(); Assert.Equal(1, await verify.ExecutionQueueItems.CountAsync()); Assert.Equal(1, await verify.ApprovalWorkflows.CountAsync());
        var task = await verify.ExecutionQueueItems.SingleAsync();
        var occurrence = await verify.NotificationOccurrences.SingleAsync(x => x.SourceId == task.PublicId && x.Kind == "ApprovalPending");
        Assert.True(await verify.UserNotifications.AnyAsync(x => x.NotificationOccurrenceId == occurrence.Id && x.RecipientSysUserId == approver.Id));
    }
}
