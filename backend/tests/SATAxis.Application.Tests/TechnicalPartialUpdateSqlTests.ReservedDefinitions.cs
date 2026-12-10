using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task ReservedTechnicalDefinitionDoesNotRecoverFromChangedVersionOrAlteredEvidence(bool changeVersion)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid id;
        await using (var db = fixture.CreateContext())
        {
            var service = Service(db);
            var source = (await service.GetTechnicalPermissionAsync(seed.Permission))!;
            var draft = await service.SaveTechnicalPermissionAsync(null, PutTechnicalPermissionRequest.From(source).ToSaveRequest()
                with { Code = "GUARDED_DRAFT", RowVersion = null });
            id = draft.Id;
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()).RevertAsync(draft.ModelChangeTaskId!.Value)).Status);
        }
        await using (var concurrent = fixture.CreateContext())
        {
            if (changeVersion)
                (await concurrent.TechnicalPermissions.SingleAsync(x => x.PublicId == id)).Description = "Cambio concurrente";
            else
            {
                var task = await concurrent.ExecutionQueueItems.SingleAsync();
                var payload = JsonNode.Parse(task.PayloadJson)!.AsObject();
                var definition = JsonNode.Parse(payload["modelDefinitionJson"]!.GetValue<string>())!.AsObject();
                definition["Name"] = "Definición alterada";
                payload["modelDefinitionJson"] = definition.ToJsonString(); task.PayloadJson = payload.ToJsonString();
            }
            await concurrent.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(verify).GetTechnicalPermissionAsync(id));
        var internalId = await verify.TechnicalPermissions.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync();
        Assert.False(await verify.TechnicalPermissionOperations.AnyAsync(x => x.TechnicalPermissionId == internalId));
        Assert.Single(await verify.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task RejectedTechnicalCreationRemainsRecoverableButRequiresANewCreateApproval(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        db.Add(TechnicalPolicy(role ? nameof(TechnicalRole) : nameof(TechnicalPermission), ExecutionOperationTypes.Create, approver));
        await db.SaveChangesAsync();
        var model = GovernanceService(db, requester);
        var id = role
            ? (await model.SaveTechnicalRoleAsync(null, PutTechnicalRoleRequest.From((await model.GetTechnicalRoleAsync(seed.Role))!).ToSaveRequest()
                with { Code = "REJECTED_ROLE", RowVersion = null, TechnicalPermissionIds = [seed.Permission], Reason = "Crear un Rol Técnico" })).Id
            : (await model.SaveTechnicalPermissionAsync(null, PutTechnicalPermissionRequest.From((await model.GetTechnicalPermissionAsync(seed.Permission))!).ToSaveRequest()
                with { Code = "REJECTED_PERMISSION", RowVersion = null, Reason = "Crear un Permiso Técnico" })).Id;
        var old = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionQueueStatuses.Paused, old.Status);
        var decisions = new AccessChangeTaskApplicationService(db, new GovernanceActor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(old.PublicId, new("Corregir el alta"))).Status);
        db.ChangeTracker.Clear();
        if (role)
        {
            var recovered = (await model.GetTechnicalRoleAsync(id))!;
            Assert.Equal(seed.Permission, Assert.Single(recovered.TechnicalPermissions).Id);
            Assert.Equal("Pending", recovered.Status); Assert.Null(recovered.ModelChangeTaskId);
            await model.SaveTechnicalRoleAsync(id, PutTechnicalRoleRequest.From(recovered).ToSaveRequest() with { Status = "Active", Reason = "Corregir el alta del Rol Técnico" });
        }
        else
        {
            var recovered = (await model.GetTechnicalPermissionAsync(id))!;
            Assert.Equal(5, recovered.Operations.Count);
            Assert.Equal("Pending", recovered.Status); Assert.Null(recovered.ModelChangeTaskId);
            await model.SaveTechnicalPermissionAsync(id, PutTechnicalPermissionRequest.From(recovered).ToSaveRequest() with { Status = "Inactive", Reason = "Corregir el alta del Permiso Técnico" });
        }
        var next = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
        Assert.NotEqual(old.Id, next.Id); Assert.Equal(ExecutionOperationTypes.Create, next.OperationType);
        Assert.Equal(ExecutionQueueStatuses.Paused, next.Status);
        next.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyProposedModelByInternalTaskIdAsync(next.Id));
        db.ChangeTracker.Clear(); next = await db.ExecutionQueueItems.SingleAsync(x => x.Id == next.Id);
        next.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(next.PublicId)).Status);
        next.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.ApplyProposedModelByInternalTaskIdAsync(next.Id);
        db.ChangeTracker.Clear();
        Assert.NotEqual("Pending", role ? (await model.GetTechnicalRoleAsync(id))!.Status : (await model.GetTechnicalPermissionAsync(id))!.Status);
        Assert.Equal(ExecutionQueueStatuses.Rejected, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == old.Id)).Status);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(true, false), InlineData(true, true)]
    public async Task RevertedTechnicalCreationRecoversItsDefinitionAndStatusOnlyPatchStillCreates(bool role, bool physical)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid id; string version; long oldTaskId; string originalDefinition;
        await using (var db = fixture.CreateContext())
        {
            var service = Service(db);
            Guid taskId;
            if (role)
            {
                if (physical)
                {
                    var reservedSource = await db.TechnicalRoles.SingleAsync();
                    var permission = await db.TechnicalPermissions.SingleAsync();
                    reservedSource.MaterializationMode = "PlatformEntitlement"; reservedSource.DefaultTargetScope = "RoleOnly";
                    reservedSource.BusinessApplicationId = permission.BusinessApplicationId; reservedSource.ConnectorId = permission.ConnectorId;
                    reservedSource.TechnicalAccessResourceId = permission.TechnicalAccessResourceId; reservedSource.Action = permission.Action;
                    await db.SaveChangesAsync();
                }
                var source = (await service.GetTechnicalRoleAsync(seed.Role))!;
                var created = await service.SaveTechnicalRoleAsync(null, PutTechnicalRoleRequest.From(source).ToSaveRequest() with
                {
                    Code = "RESERVED_ROLE", Name = "Rol reservado", RowVersion = null,
                    TechnicalPermissionIds = [seed.Permission], RoleRelations = [new(seed.Role)],
                    Operations = physical ? [new(null, "Grant", "Override", "Automatic", "RoleOnly", null, 73, 0, "None", "Active")] : []
                });
                id = created.Id; version = created.RowVersion; taskId = created.ModelChangeTaskId!.Value;
                Assert.Empty(created.TechnicalPermissions); Assert.Empty(created.IncludedRoles);
            }
            else
            {
                var connection = await db.TechnicalConnections.SingleAsync(); connection.Type = "SqlServer";
                var connector = await db.Connectors.SingleAsync();
                var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Personalizado", Kind = "SqlCustomCommand" };
                connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "Native", mechanisms = new[] { mechanism } }, Json);
                await db.SaveChangesAsync();
                var application = await db.BusinessApplications.SingleAsync();
                var operations = new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type =>
                    new TechnicalPermissionOperationModel(null, type, type == "Grant" ? "Automatic" : "InheritConnector",
                        type == "Grant" ? "SELECT 73 /* Comando propio conservado */" : null,
                        type == "Grant" ? 73 : null, type == "Grant" ? 0 : null, type == "Grant" ? "None" : null, "Active")).ToArray();
                var created = await service.SaveTechnicalPermissionAsync(null, new("RESERVED_PERMISSION", "Permiso reservado",
                    application.PublicId, connector.PublicId, null, new PutTechnicalPermissionResourceRequest
                    { ResourceType = "Object", ExternalReference = "QA_RESERVADO", ExternalReferenceType = "SqlCustomCommand" },
                    "SqlCustomCommand", "Descripción conservada", "Medium", "Active", Operations: operations) { AccessMechanismId = mechanism.Id });
                id = created.Id; version = created.RowVersion; taskId = created.ModelChangeTaskId!.Value;
                Assert.Empty(created.Operations);
            }
            oldTaskId = await db.ExecutionQueueItems.Where(x => x.PublicId == taskId).Select(x => x.Id).SingleAsync();
            originalDefinition = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == oldTaskId)).AfterJson;
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()).RevertAsync(taskId)).Status);
        }
        await fixture.StartAsync(provider => new TechnicalAccessModelsController(Service(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        JsonObject recovered;
        await using (var db = fixture.CreateContext())
        {
            recovered = await ReadPutAsync(db, role, id);
            Assert.Equal("Pending", recovered["status"]!.GetValue<string>());
            Assert.Equal(version, recovered["rowVersion"]!.GetValue<string>());
            if (role)
            {
                Assert.Equal(seed.Permission.ToString(), recovered["technicalPermissionIds"]![0]!.GetValue<string>());
                Assert.Equal(seed.Role.ToString(), recovered["roleRelations"]![0]!["contributingTechnicalRoleId"]!.GetValue<string>());
                Assert.Empty(await db.TechnicalRolePermissions.ToListAsync());
                Assert.Empty(await db.TechnicalRoleCompositions.ToListAsync());
                if (physical) Assert.Equal(73, recovered["operations"]!.AsArray()
                    .Single(x => x!["operationType"]!.GetValue<string>() == "Grant")!["timeoutSeconds"]!.GetValue<int>());
            }
            else
            {
                var grant = recovered["operations"]!.AsArray().Single(x => x!["operationType"]!.GetValue<string>() == "Grant")!;
                Assert.Equal("SELECT 73 /* Comando propio conservado */", grant["commandTemplate"]!.GetValue<string>());
                Assert.Equal(73, grant["timeoutSeconds"]!.GetValue<int>());
                Assert.Equal(5, recovered["operations"]!.AsArray().Count);
                var internalId = await db.TechnicalPermissions.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync();
                Assert.False(await db.TechnicalPermissionOperations.AnyAsync(x => x.TechnicalPermissionId == internalId));
            }
        }
        var route = $"/api/technicalaccessmodels/technical{(role ? "roles" : "permissions")}/{id}";
        var finalStatus = role ? "Active" : "Inactive";
        // Una segunda propuesta abandonada puede cambiar campos que la reserva nunca aplicó.
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route,
            Patch(version, new() { ["status"] = finalStatus, ["name"] = "Última definición reservada" })));
        await using (var db = fixture.CreateContext())
        {
            var latest = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()).RevertAsync(latest.PublicId)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            recovered = await ReadPutAsync(db, role, id);
            Assert.Equal("Última definición reservada", recovered["name"]!.GetValue<string>());
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["status"] = finalStatus })));
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
            Assert.NotEqual(oldTaskId, task.Id); Assert.Equal(ExecutionOperationTypes.Create, task.OperationType);
            Assert.Equal(originalDefinition, (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == oldTaskId)).AfterJson);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Service(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
            task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var applied = await ReadPutAsync(db, role, id);
            Assert.Equal(finalStatus, applied["status"]!.GetValue<string>());
            foreach (var field in role ? new[] { "technicalPermissionIds", "roleRelations" } : new[] { "operations" })
                Assert.True(JsonNode.DeepEquals(recovered[field], applied[field]), field);
        }
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["name"] = "Versión obsoleta" })));
    }
}
