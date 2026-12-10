using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task RoleActivationFreezesItsSoDPopulationBeforeApplyingTheProposal()
        => AssertActivationPopulationCheckpointAsync(role: true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PermissionActivationFreezesItsSoDPopulationBeforeApplyingTheProposal()
        => AssertActivationPopulationCheckpointAsync(role: false);

    private static async Task AssertActivationPopulationCheckpointAsync(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        const long originalPersonId = 7001;
        const long changedPersonId = 7002;

        await using var db = fixture.CreateContext();
        var service = Service(db);
        Guid taskPublicId;
        if (role)
        {
            var entity = await db.TechnicalRoles.SingleAsync(x => x.PublicId == seed.Role);
            entity.Status = "Inactive";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var model = (await service.GetTechnicalRoleAsync(seed.Role))!;
            taskPublicId = (await service.SaveTechnicalRoleAsync(
                seed.Role,
                PutTechnicalRoleRequest.From(model).ToSaveRequest() with { Status = "Active" }))
                .ModelChangeTaskId!.Value;
        }
        else
        {
            var entity = await db.TechnicalPermissions.SingleAsync(x => x.PublicId == seed.Permission);
            entity.Status = "Inactive";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var model = (await service.GetTechnicalPermissionAsync(seed.Permission))!;
            taskPublicId = (await service.SaveTechnicalPermissionAsync(
                seed.Permission,
                PutTechnicalPermissionRequest.From(model).ToSaveRequest() with { Status = "Active" }))
                .ModelChangeTaskId!.Value;
        }

        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskPublicId);
        Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
        task.Status = ExecutionQueueStatuses.Running;
        task.LockedByWorkerName = "worker-modelo-tecnico";
        task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        var payload = JsonNode.Parse(task.PayloadJson)!.AsObject();
        payload["personIds"] = JsonSerializer.SerializeToNode(new[] { originalPersonId });
        task.PayloadJson = payload.ToJsonString();
        await db.SaveChangesAsync();

        var first = await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var population = await service.PrepareActivationPopulationCheckpointByInternalTaskIdAsync(task.Id, ct);
            await AssertTechnicalQueueProgressAsync(fixture, task.Id);
            return population;
        }, isolationLevel: IsolationLevel.Serializable);
        Assert.Equal(new[] { originalPersonId }, first);

        db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        payload = JsonNode.Parse(task.PayloadJson)!.AsObject();
        payload["personIds"] = JsonSerializer.SerializeToNode(new[] { changedPersonId });
        task.PayloadJson = payload.ToJsonString();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var second = await Service(db).PrepareActivationPopulationCheckpointByInternalTaskIdAsync(task.Id);
        var persisted = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == task.Id);
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        var checkpoint = PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!;

        Assert.Equal(first, second);
        Assert.Equal(role ? nameof(TechnicalRole) : nameof(TechnicalPermission), checkpoint.EntityType);
        Assert.Equal(task.EntityId, checkpoint.EntityId);
        Assert.Equal(new[] { originalPersonId }, checkpoint.PersonIds);
        Assert.Null(PolicyAccessReconciliationCheckpoint.Read(persisted.ResultJson));
        Assert.Null(PolicyActivationPopulationCheckpoint.Read(persisted.ResultJson));
        var projected = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        Assert.Equal(checkpoint.PersonIds, PolicyActivationPopulationCheckpoint.Read(projected.ResultJson)!.PersonIds);

        // SoD y aplicación leen la misma población, aunque la cola sólo tenga progreso operativo.
        var appliedPeople = await new SoDActivationGuard(db).ExecuteAsync(task.Id, async ct =>
        {
            var result = await Service(db).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct);
            await AssertTechnicalQueueProgressAsync(fixture, task.Id);
            return result;
        });
        db.ChangeTracker.Clear();
        snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        Assert.NotNull(snapshot.AppliedAt);
        Assert.NotNull(PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson));
        Assert.Equal(first, PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PersonIds);
        Assert.Equal(appliedPeople, await Service(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
        Assert.Null(PolicyAccessReconciliationCheckpoint.Read((await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).ResultJson));
    }

    private static async Task AssertTechnicalQueueProgressAsync(PartialUpdateSqlFixture fixture, long taskId)
    {
        await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var queue = new ExecutionQueueService(progressDb);
        await queue.HeartbeatByInternalIdAsync(taskId, "worker-modelo-tecnico", TimeSpan.FromMinutes(10), timeout.Token);
        var progress = await queue.UpdateOwnedProgressByInternalIdAsync(taskId, "worker-modelo-tecnico", TimeSpan.FromMinutes(10),
            new(53, 0, 1, "Validación transaccional del modelo técnico", "tecnico-v1"), timeout.Token);
        Assert.Equal(53, progress!.ProgressPercent);
    }
}
