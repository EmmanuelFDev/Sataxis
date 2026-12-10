using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountModelHttpPreservesOriginalVersionsAndRequiresTheCompleteCommand()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data;
        await using (var db = fixture.CreateContext()) data = await SeedAsync(db, approvals: true);
        await fixture.StartAsync(sp =>
        {
            var model = Model(sp.GetRequiredService<SataxisDbContext>(), data.Requester);
            return new PersonApplicationConnectorAccountRecipientsController(model, accountModels: model);
        });
        var route = $"/api/persons/{data.Person.PublicId}/applicationconnectoraccountrecipients/accounts/{data.Account.PublicId}/model";
        var body = JsonSerializer.SerializeToNode(CompleteRequest(data), new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Put, route, body.ToJsonString()));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, body.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var field in new[] { "rowVersion", "username", "domain", "isPrivileged", "notes", "status", "mainAccountChange",
            "addedConnectorIds", "removedRecipients", "operationReason" })
        {
            var missing = (JsonObject)body.DeepClone(); missing.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, missing.ToJsonString()));
        }
        var invalid = (JsonObject)body.DeepClone(); invalid["personId"] = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, invalid.ToJsonString()));
        invalid = (JsonObject)body.DeepClone(); invalid["removedRecipients"]![0]!["rowVersion"] = null;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, invalid.ToJsonString()));
        invalid = (JsonObject)body.DeepClone(); invalid["rowVersion"] = Convert.ToBase64String(new byte[8]);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, invalid.ToJsonString()));
        invalid = (JsonObject)body.DeepClone(); invalid["removedRecipients"]![0]!["rowVersion"] = Convert.ToBase64String(new byte[8]);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, invalid.ToJsonString()));
        invalid = (JsonObject)body.DeepClone(); invalid["addedConnectorIds"] = new JsonArray(JsonValue.Create(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, invalid.ToJsonString()));
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Put,
            route.Replace(data.Person.PublicId.ToString(), Guid.NewGuid().ToString()), body.ToJsonString()));
        await using (var verify = fixture.CreateContext())
        {
            Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
            Assert.Empty(await verify.AuditLogs.ToArrayAsync());
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, body.ToJsonString()));
        await AssertOriginalAsync(fixture, data);
        await using var final = fixture.CreateContext();
        Assert.Equal(4, await final.ApprovalWorkflows.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompleteAccountApplicationRollsBackEveryPartWhenAuditFails()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; long taskId;
        await using (var seed = fixture.CreateContext())
        {
            data = await SeedAsync(seed, approvals: false);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Model(seed, data.Requester).SaveModelAsync(
                data.Person.PublicId, data.Account.PublicId, CompleteRequest(data))).Status);
            var task = await seed.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
            await seed.SaveChangesAsync(); taskId = task.Id;
        }
        await using (var applying = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => Model(applying, data.Requester, new FailingAudit()).ApplyModelByInternalIdAsync(taskId));
        await AssertOriginalAsync(fixture, data);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateAccountAttributesWaitForTheIndependentStateApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: true);
        var attributes = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        attributes.ExecutionMode = ActionExecutionModes.Immediate; attributes.RequiredApprovalCount = 0; attributes.ApprovalLevels = [];
        var state = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Activate);
        state.OperationType = ExecutionOperationTypes.Deactivate;
        // La colección persistida conserva la autoridad de las operaciones de la política.
        db.RemoveRange(state.Operations);
        state.Operations.Clear();
        state.Operations.Add(new() { OperationType = ExecutionOperationTypes.Deactivate });
        await db.SaveChangesAsync();
        data.Account.Status = "Active"; await db.SaveChangesAsync();
        var request = CompleteRequest(data);
        request.AddedConnectorIds = []; request.RemovedRecipients = []; request.MainAccountChange = null;
        // Una desactivación no necesita nuevos destinos físicos.
        request.Status = "Inactive";
        Assert.Equal(UseCaseHttpStatus.Ok, (await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId, request)).Status);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(new ModelChangePolicyScope(nameof(Account), ExecutionOperationTypes.Deactivate).Key, flow.OperationType);
        await using (var check = fixture.CreateContext())
        {
            var account = await check.Accounts.SingleAsync(x => x.Id == data.Account.Id);
            Assert.Equal("Original", account.Notes); Assert.Equal("Active", account.Status); Assert.False(account.IsPrivileged);
        }
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver))
            .ApproveAsync(task.PublicId, new("Aprobar estado y habilitar el conjunto", flow.PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Model(db, data.Requester).ApplyModelByInternalIdAsync(task.Id);
        await using var final = fixture.CreateContext();
        var saved = await final.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal("Cambio completo", saved.Notes); Assert.Equal("Inactive", saved.Status); Assert.True(saved.IsPrivileged);
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
