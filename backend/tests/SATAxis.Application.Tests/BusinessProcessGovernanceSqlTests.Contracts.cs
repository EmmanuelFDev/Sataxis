using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ProcessPutRegistersTheCompleteGovernedProposal() => VerifyHttpAsync(HttpMethod.Put);
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ProcessPostUpdateRegistersTheCompleteGovernedProposal() => VerifyHttpAsync(HttpMethod.Post);
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ProcessPatchRegistersTheCompleteGovernedProposal() => VerifyHttpAsync(HttpMethod.Patch);

    private static async Task VerifyHttpAsync(HttpMethod method)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); Seeded data;
        await using (var setup = fixture.CreateContext()) data = await SeedAsync(setup);
        await StartHttpAsync(fixture, data);
        var route = $"/api/businessprocesses/{data.Type.PublicId}" + (method == HttpMethod.Post ? "/update" : "");
        var full = JsonSerializer.SerializeToNode(Request(data, "mixed"), new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        var body = method == HttpMethod.Patch ? new JsonObject { ["rowVersion"] = Convert.ToBase64String(data.Type.RowVersion), ["operationReason"] = "Cambio solicitado",
            ["changes"] = new JsonObject { ["name"] = "Nuevo", ["status"] = "Inactive" } } : full;
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(method, route, body.ToJsonString()));
        fixture.SetRole(SysRoleCodes.Auditor);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(method, route, body.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var missing = body.DeepClone().AsObject(); missing.Remove("rowVersion");
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(method, route, missing.ToJsonString()));
        var unknown = body.DeepClone().AsObject();
        if (method == HttpMethod.Patch) unknown["changes"]!["requiredApprovalCount"] = 0;
        else unknown["requiredApprovalCount"] = 0;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(method, route, unknown.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(method, route, body.ToJsonString()));
        using var response = JsonDocument.Parse(fixture.LastResponseBody);
        Assert.Equal("Original", response.RootElement.GetProperty("name").GetString());
        Assert.Equal("Active", response.RootElement.GetProperty("status").GetString());
        Assert.Equal(2, response.RootElement.GetProperty("governedTask").GetProperty("approvalRequirements").GetArrayLength());
        await using var verify = fixture.CreateContext(); var task = await verify.ExecutionQueueItems.SingleAsync();
        Assert.Equal(2, await verify.ApprovalWorkflows.CountAsync());
        Assert.Equal(data.Type.RowVersion, (await verify.BusinessProcesses.SingleAsync()).RowVersion);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(2, payload.RootElement.GetProperty("operationTypes").GetArrayLength());
        Assert.Equal("Cambio solicitado", payload.RootElement.GetProperty("reason").GetString());
        Assert.Equal("HumanCaptured", payload.RootElement.GetProperty("reasonContext").GetProperty("origin").GetString());
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync();
        using var after = JsonDocument.Parse(snapshot.AfterJson); Assert.Equal("Nuevo", after.RootElement.GetProperty("name").GetString());
        Assert.Equal("Inactive", after.RootElement.GetProperty("status").GetString());
        await using (var concurrent = fixture.CreateContext())
        {
            (await concurrent.BusinessProcesses.SingleAsync()).Description = "Cambio concurrente"; await concurrent.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(method, route, body.ToJsonString()));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessHttpCreationReturnsItsPendingTaskAndAnInertDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); Seeded data;
        await using (var setup = fixture.CreateContext()) data = await SeedAsync(setup);
        await StartHttpAsync(fixture, data); fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.Created, await fixture.SendAsync(HttpMethod.Post, "/api/businessprocesses",
            JsonSerializer.Serialize(new SaveBusinessProcessRequest(null, "ALTA", "Alta", "Descripción", "Active", "Alta solicitada"), new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        using var response = JsonDocument.Parse(fixture.LastResponseBody);
        Assert.Equal("Inactive", response.RootElement.GetProperty("status").GetString());
        Assert.Equal("PendingApproval",
            response.RootElement.GetProperty("governedTask").GetProperty("workerDispatch").GetProperty("status").GetString());
        await using var verify = fixture.CreateContext(); var created = await verify.BusinessProcesses.SingleAsync(x => x.Code == "ALTA");
        Assert.True(created.CreationPending); Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        using var payload = JsonDocument.Parse((await verify.ExecutionQueueItems.SingleAsync()).PayloadJson);
        Assert.Equal("Alta solicitada", payload.RootElement.GetProperty("reason").GetString());
        Assert.Single(await verify.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal(AccessChangeSnapshotStatuses.PendingApproval, (await verify.AccessChangeEntitySnapshots.SingleAsync()).Status);
    }

    private static Task StartHttpAsync(PartialUpdateSqlFixture fixture, Seeded data) => fixture.StartAsync(provider =>
    {
        var db = provider.GetRequiredService<SataxisDbContext>(); var boundary = new RelationshipPublicBoundaryService(db);
        return new BusinessProcessesController(new CrudService<BusinessProcess>(db, PartialUpdateSqlFixture.Audit(db)), null!,
            Lifecycle(db, data), boundary, null!, Service(db, data), provider.GetRequiredService<IOptions<JsonOptions>>());
    });
}
