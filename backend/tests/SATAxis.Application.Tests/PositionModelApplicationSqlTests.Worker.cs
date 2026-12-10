using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionWorkerResumesOnlyMissingChildrenWithoutAddingPeopleOrTargets()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); var task = await ProposeAsync(db, seed);
        await AssignAsync(db, seed, 0); await AssignAsync(db, seed, 1);
        var queue = new ExecutionQueueService(db);
        var handler = new AccessImpactQueueJobHandler(new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!),
            new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!, executionQueue: queue, positionModels: Models(db));
        var item = (await queue.GetByInternalIdAsync(task.Id))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(new(item, QueuePayload.Parse(task.PayloadJson), new SqlRuntime(fixture, task.Id, true)), default));
        db.ChangeTracker.Clear(); Assert.Single(await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == task.Id).ToArrayAsync());
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); var frozen = snapshot.ApplicationCheckpointJson;
        await AssignAsync(db, seed, 2);
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Roles[1].Id, TechnicalPermissionId = seed.Permissions[4].Id });
        (await db.TechnicalConnections.SingleAsync()).ConfigurationJson = "{\"server\":\"nuevo.example.invalid\"}";
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Attempts = 2; await db.SaveChangesAsync();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            item = (await queue.GetByInternalIdAsync(task.Id))!;
            await handler.HandleAsync(new(item, QueuePayload.Parse(task.PayloadJson), new SqlRuntime(fixture, task.Id)), default);
            db.ChangeTracker.Clear();
        }
        var children = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == task.Id).ToArrayAsync();
        Assert.Equal(seed.People.Take(2).Select(x => x.Id).Order(), children.Select(x => x.EntityId!.Value).Order());
        Assert.Equal(2, children.Length);
        Assert.All(children, child =>
        {
            var request = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(child.PayloadJson)!;
            Assert.Equal(new[] { seed.Permissions[1].Id }, request.ReconciliationScope!.GrantTechnicalPermissionIds);
            Assert.Equal(new[] { seed.Permissions[0].Id }, request.ReconciliationScope.RemovedTechnicalPermissionIds);
        });
        snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.Equal(frozen, snapshot.ApplicationCheckpointJson);
        snapshot.ApplicationCheckpointJson = null; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionDependencyCheckStillBlocksMutationWhileHeartbeatAndProgressContinue()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); var task = await ProposeAsync(db, seed);
        db.Add(new ExecutionQueueItem { EntityType = nameof(Person), EntityId = seed.People[0].Id,
            ParentExecutionQueueItemId = task.Id, JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, QueueName = ExecutionQueueNames.IamAccess, PayloadJson = "{}" });
        await db.SaveChangesAsync();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct));
            Assert.Contains("ya tiene hijos", error.Message); await AssertProgressAsync(fixture, task.Id);
        }, isolationLevel: IsolationLevel.Serializable);
        Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
        Assert.Equal(seed.Roles[0].Id, (await db.PositionLaborRoles.SingleAsync()).LaborRoleId);
    }

    private sealed class SqlRuntime(PartialUpdateSqlFixture fixture, long taskId, bool stopAfterFirst = false) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public async Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); await using var db = fixture.CreateContext();
            if (stopAfterFirst && await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == taskId, cancellationToken))
                throw new InvalidOperationException("Interrupción de prueba después del primer hijo de Posición.");
        }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(taskId, "worker-posicion", TimeSpan.FromMinutes(10),
                new(percent, current, total, message, checkpointToken), cancellationToken);
        }
    }

    [LiveSqlServerTheory, InlineData(false, false), InlineData(true, false), InlineData(false, true), InlineData(true, true), Trait("Category", "LiveConnector")]
    public async Task AuthorizedScheduledFormalBoundariesDoNotRequireAnotherApprovalOfThePosition(bool ending, bool additional)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); seed.Position.Status = "Inactive"; await AssignAsync(db, seed, 0);
        var boundary = DateTimeOffset.UtcNow.AddSeconds(2);
        var context = await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == seed.Pairs[0].Id);
        if (additional)
        {
            context.ValidTo = DateTimeOffset.UtcNow.AddDays(-1);
            var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = seed.People[0].Id, LaborRoleId = seed.Roles[4].Id,
                PersonOrganizationalAssignmentId = assignment.Id, ValidFrom = ending ? DateTimeOffset.UtcNow.AddDays(-1) : boundary,
                ValidTo = ending ? boundary : DateTimeOffset.UtcNow.AddDays(1) });
        }
        else
        {
            context.ValidFrom = ending ? DateTimeOffset.UtcNow.AddDays(-1) : boundary;
            context.ValidTo = ending ? boundary : DateTimeOffset.UtcNow.AddDays(1);
        }
        await db.SaveChangesAsync(); var task = await ProposeAsync(db, seed, status: "Active");
        var remaining = boundary.AddMilliseconds(30) - DateTimeOffset.UtcNow;
        if (remaining > TimeSpan.Zero) await Task.Delay(remaining);
        await new SoDActivationGuard(db).ExecuteAsync(task.Id, ct => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct));
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(snapshot.AppliedAt);
        var scope = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PersonScopes[seed.People[0].Id];
        var scheduledPermissionId = seed.Permissions[additional ? 4 : 2].Id;
        Assert.Equal(!ending, scope.GrantTechnicalPermissionIds!.Contains(scheduledPermissionId));
        Assert.Contains(seed.Permissions[1].Id, scope.GrantTechnicalPermissionIds!);
        Assert.Empty(scope.RemovedTechnicalPermissionIds!); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
