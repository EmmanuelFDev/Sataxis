using System.Data;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("LogicalContainer"), InlineData("PlatformEntitlement"), InlineData(null)]
    public async Task TechnicalCreationAcceptsOnlyValidOperationsAndBlocksDeletionUntilApplied(string? roleMode)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await fixture.StartAsync(provider => new TechnicalAccessModelsController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);

        var entity = roleMode is null ? nameof(TechnicalPermission) : nameof(TechnicalRole);
        var route = roleMode is null ? "/api/technicalaccessmodels/technicalpermissions" : "/api/technicalaccessmodels/technicalroles";
        var request = new JsonObject
        {
            ["code"] = "ALTA_API", ["name"] = "Alta de prueba", ["reason"] = "Verificar el alta técnica"
        };
        await using var db = fixture.CreateContext();
        var source = (await Service(db).GetTechnicalPermissionAsync(seed.Permission))!;
        if (roleMode != TechnicalRoleMaterializationModes.LogicalContainer)
        {
            request["businessApplicationId"] = source.BusinessApplicationId;
            request["connectorId"] = source.ConnectorId;
            request["technicalAccessResourceId"] = source.TechnicalAccessResourceId;
            request["action"] = source.Action.ToLowerInvariant();
        }
        if (roleMode is null)
        {
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, request.ToJsonString()));
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            request["operations"] = JsonSerializer.SerializeToNode(source.Operations, Json);
        }
        else if (roleMode == TechnicalRoleMaterializationModes.PlatformEntitlement)
        {
            request["materializationMode"] = roleMode;
            request["defaultTargetScope"] = TechnicalRoleOperationTargetScopes.RoleOnly;
        }
        else
        {
            request["technicalPermissionIds"] = new JsonArray(JsonValue.Create(seed.Permission));
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, request.ToJsonString()));
        var receipt = JsonNode.Parse(fixture.LastResponseBody)!;
        var publicId = receipt["id"]!.GetValue<Guid>();
        var creation = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionOperationTypes.Create, creation.OperationType);
        if (roleMode is not null)
        {
            var payload = JsonNode.Parse(creation.PayloadJson)!;
            var definition = JsonNode.Parse(payload["modelDefinitionJson"]!.GetValue<string>())!;
            Assert.Empty(Assert.IsType<JsonArray>(definition["Operations"]));
        }

        var lifecycle = new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await RequestTechnicalDeletionAsync(lifecycle, entity, publicId)).Status);
        creation.Status = ExecutionQueueStatuses.Failed;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await RequestTechnicalDeletionAsync(lifecycle, entity, publicId)).Status);
        creation.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await RequestTechnicalDeletionAsync(lifecycle, entity, publicId)).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());

        await Service(db).ApplyProposedModelByInternalTaskIdAsync(creation.Id);
        db.ChangeTracker.Clear();
        creation = await db.ExecutionQueueItems.SingleAsync();
        creation.Status = ExecutionQueueStatuses.Completed;
        creation.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        if (roleMode is not null)
        {
            var applied = (await Service(db).GetTechnicalRoleAsync(publicId))!;
            Assert.Equal(roleMode, applied.MaterializationMode);
            Assert.Equal("Active", applied.Status);
            Assert.Equal("Medium", applied.Criticality);
        }
        else
        {
            var applied = (await Service(db).GetTechnicalPermissionAsync(publicId))!;
            Assert.Equal(source.Action, applied.Action);
            Assert.Equal("Active", applied.Status);
            Assert.Equal("Medium", applied.Criticality);
        }
        Assert.Equal(UseCaseHttpStatus.Created, (await RequestTechnicalDeletionAsync(lifecycle, entity, publicId)).Status);
        var deletion = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Delete);
        Assert.Equal(creation.Id, deletion.PredecessorExecutionQueueItemId);
        Assert.False(await DeletionTargetIsDeletedAsync(db, entity, creation.EntityId!.Value));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await RequestTechnicalDeletionAsync(lifecycle, entity, publicId)).Status);
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(Connector)), InlineData(nameof(TechnicalConnection)), InlineData(nameof(TechnicalRole)), InlineData(nameof(TechnicalPermission))]
    public async Task TechnicalDeletionRollsBackAndAllowsHeartbeatBeforeItsBusinessCommit(string entity)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        var seed = await SeedDeletionTargetAsync(db, entity);
        db.Add(TechnicalPolicy(entity, ExecutionOperationTypes.Delete, approver)); await db.SaveChangesAsync();
        var service = DeletionService(db, requester);
        Assert.Equal(UseCaseHttpStatus.Created, (await RequestTechnicalDeletionAsync(service, entity, seed.PublicId)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new GovernanceActor(approver)).ApproveAsync(task.PublicId)).Status);
        task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = "worker-modelo-tecnico";
        task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyDeletionAsync(DeletionService(db, requester, new FailingAudit()), entity, seed.Id, task.Id));
        await using (var rollback = fixture.CreateContext())
        {
            Assert.False(await DeletionTargetIsDeletedAsync(rollback, entity, seed.Id));
            Assert.Null((await rollback.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Single(await rollback.AuditLogs.Where(x => x.Action == "Request" + entity + "Deletion").ToArrayAsync());
            Assert.False(await rollback.AuditLogs.AnyAsync(x => x.Action == "Delete"));
        }
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDeletionAsync(service, entity, seed.Id, task.Id)).Status);
            await AssertTechnicalQueueProgressAsync(fixture, task.Id);
            return true;
        }, isolationLevel: IsolationLevel.Serializable);
        await using var verify = fixture.CreateContext();
        Assert.True(await DeletionTargetIsDeletedAsync(verify, entity, seed.Id));
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete"));
        Assert.Equal(53, (await verify.ExecutionQueueItems.SingleAsync()).ProgressPercent);
        Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDeletionAsync(service, entity, seed.Id, task.Id)).Status);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete"));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(Connector), false), InlineData(nameof(Connector), true)]
    [InlineData(nameof(TechnicalConnection), false), InlineData(nameof(TechnicalConnection), true)]
    [InlineData(nameof(TechnicalRole), false), InlineData(nameof(TechnicalRole), true)]
    [InlineData(nameof(TechnicalPermission), false), InlineData(nameof(TechnicalPermission), true)]
    public async Task TechnicalDeletionRejectsAChangedDefinitionOrTamperedApprovedPayload(string entity, bool payload)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        var seed = await SeedDeletionTargetAsync(db, entity);
        db.Add(TechnicalPolicy(entity, ExecutionOperationTypes.Delete, approver)); await db.SaveChangesAsync();
        var service = DeletionService(db, requester);
        Assert.Equal(UseCaseHttpStatus.Created, (await RequestTechnicalDeletionAsync(service, entity, seed.PublicId)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new GovernanceActor(approver)).ApproveAsync(task.PublicId)).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var changed = fixture.CreateContext())
        {
            if (payload)
            {
                var persisted = await changed.ExecutionQueueItems.SingleAsync();
                var node = JsonNode.Parse(persisted.PayloadJson)!.AsObject(); node["dryRun"] = true; persisted.PayloadJson = node.ToJsonString();
            }
            else
            {
                switch (entity)
                {
                    case nameof(Connector): (await changed.Connectors.SingleAsync()).Name = "Definición posterior"; break;
                    case nameof(TechnicalConnection): (await changed.TechnicalConnections.SingleAsync()).Name = "Definición posterior"; break;
                    case nameof(TechnicalRole): (await changed.TechnicalRoles.SingleAsync()).Name = "Definición posterior"; break;
                    case nameof(TechnicalPermission): (await changed.TechnicalPermissions.SingleAsync()).Name = "Definición posterior"; break;
                }
            }
            await changed.SaveChangesAsync();
        }
        await Assert.ThrowsAnyAsync<Exception>(() => ApplyDeletionAsync(service, entity, seed.Id, task.Id));
        await using var verify = fixture.CreateContext();
        Assert.False(await DeletionTargetIsDeletedAsync(verify, entity, seed.Id));
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Single(await verify.AuditLogs.Where(x => x.Action == "Request" + entity + "Deletion").ToArrayAsync());
        Assert.False(await verify.AuditLogs.AnyAsync(x => x.Action == "Delete"));
    }

    private static TechnicalCatalogLifecycleService DeletionService(SataxisDbContext db, SysUser requester, IAuditWriter? audit = null)
        => new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, new GovernanceActor(requester)), new AccessImpactPopulationQuery(db));

    private static Task<UseCaseResponse> RequestTechnicalDeletionAsync(TechnicalCatalogLifecycleService service, string entity, Guid id) => entity switch
    {
        nameof(Connector) => service.DeleteConnectorAsync(id, operationReason: "Retirar el Conector"),
        nameof(TechnicalConnection) => service.DeleteTechnicalConnectionAsync(id, operationReason: "Retirar la Conexión Técnica"),
        nameof(TechnicalRole) => service.DeleteTechnicalRoleAsync(id, operationReason: "Retirar el Rol Técnico"),
        nameof(TechnicalPermission) => service.DeleteTechnicalPermissionAsync(id, operationReason: "Retirar el Permiso Técnico"),
        _ => throw new ArgumentOutOfRangeException(nameof(entity))
    };
}
