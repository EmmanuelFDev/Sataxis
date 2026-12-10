using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, true), InlineData(true, false)]
    [InlineData(false, true), InlineData(false, false)]
    public async Task GovernedTechnicalCreationCanBeFollowedByItsOwnApprovedOrRejectedDeletion(bool connector, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var entity = connector ? nameof(Connector) : nameof(TechnicalConnection);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, entity, 1);
        var payload = await TechnicalCreationPayloadAsync(fixture, seed, connector, "Inactive");
        await using var db = fixture.CreateContext();
        var created = connector ? await GovernedConnectors(db).CreateAsync(payload) : await GovernedConnections(db).CreateAsync(payload);
        Assert.Equal(UseCaseHttpStatus.Ok, created.Status);
        var response = JsonSerializer.SerializeToNode(created.Value, Json)!;
        var createdId = response["id"]!.GetValue<Guid>();
        var creationId = response["governedTask"]!["id"]!.GetValue<Guid>();
        var decisions = new AccessChangeTaskApplicationService(db, approver);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(creationId)).Status);
        var creation = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == creationId);
        creation.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await ApplyTechnicalModelThroughWorkerAsync(db, connector, creation.Id);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        creation.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        if (!await db.ActionGovernancePolicies.AnyAsync(x => x.EntityType == entity && x.OperationType == ExecutionOperationTypes.Delete && x.Status == "Active"))
        {
            db.Add(new ActionGovernancePolicy { Code = "BAJA-TECNICA", Name = "Baja técnica", EntityType = entity,
                OperationType = ExecutionOperationTypes.Delete, ExecutionMode = "Governed", Status = "Active",
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.SysUserPublicId }] });
            await db.SaveChangesAsync();
        }
        var lifecycle = new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db), ModelTasks(db), new AccessImpactPopulationQuery(db));
        var requested = connector
            ? await lifecycle.DeleteConnectorAsync(createdId, operationReason: "Retirar el Conector")
            : await lifecycle.DeleteTechnicalConnectionAsync(createdId, operationReason: "Retirar la Conexión Técnica");
        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var deletion = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Delete);
        Assert.Equal(ExecutionQueueStatuses.Paused, deletion.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(deletion.PublicId)
            : await decisions.RejectAsync(deletion.PublicId, new("Conservar la definición técnica"))).Status);
        deletion.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(deletion.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, lifecycle);
        var context = new ExecutionQueueJobContext(item, QueuePayload.Parse(item.PayloadJson), new TechnicalModelRuntime());
        if (approve) await handler.HandleAsync(context, default);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(context, default));
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve, connector
            ? (await verify.Connectors.IgnoreQueryFilters().SingleAsync(x => x.PublicId == createdId)).IsDeleted
            : (await verify.TechnicalConnections.IgnoreQueryFilters().SingleAsync(x => x.PublicId == createdId)).IsDeleted);
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == deletion.Id);
        Assert.Equal(approve, snapshot.AppliedAt.HasValue);
        Assert.Equal(approve ? 1 : 0, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == entity));
        if (approve)
        {
            await handler.HandleAsync(context, default);
            Assert.Equal(snapshot.AppliedAt, (await verify.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == deletion.Id)).AppliedAt);
            Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == entity));
        }
    }
}
