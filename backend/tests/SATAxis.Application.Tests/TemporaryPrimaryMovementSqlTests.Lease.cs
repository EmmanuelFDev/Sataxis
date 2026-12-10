using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task MovementAndItsCancellationAllowHeartbeatBeforeTheirBusinessCommit(bool cancellation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture); await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync(); var service = Service(db);
        var from = DateTimeOffset.UtcNow.AddDays(2);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.MoveAsync(source.PublicId,
            new(seed.Target, from, true, from.AddDays(1), Convert.ToBase64String(source.RowVersion), "Movimiento con reserva"))).Status);
        var queueId = await RunningAsync(db, ExecutionOperationTypes.Move); var assignmentId = source.Id;
        if (cancellation)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
            var original = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId);
            original.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
            var movement = await db.PersonOrganizationalMovements.SingleAsync(); assignmentId = movement.TargetAssignmentId;
            Assert.Equal(UseCaseHttpStatus.Created, (await service.CancelMovementAsync(movement.PublicId,
                new(Convert.ToBase64String(movement.RowVersion), "Cancelar con reserva"))).Status);
            queueId = await RunningAsync(db, ExecutionOperationTypes.UpdateAttributes);
        }
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var applied = cancellation ? await service.ApplyPlanCancellationByInternalIdAsync(assignmentId, queueId)
                : await service.ApplyMovementByInternalIdAsync(assignmentId, queueId);
            Assert.True(applied.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(applied.Value));
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == queueId).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 73)
                .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(5)), timeout.Token));
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Equal(cancellation ? 3 : 1, await db.PersonOrganizationalAssignments.CountAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queueId)).AppliedAt);
        Assert.Equal(73, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId)).ProgressPercent);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingMovementStillBlocksAnotherPlanWithoutHoldingItsOperationalReservation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture); await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync(); var service = Service(db);
        var request = new MovePersonOrganizationalAssignmentRequest(seed.Target, DateTimeOffset.UtcNow.AddDays(2), false, null,
            Convert.ToBase64String(source.RowVersion), "Movimiento pendiente");
        Assert.Equal(UseCaseHttpStatus.Created, (await service.MoveAsync(source.PublicId, request)).Status);
        var queue = await db.ExecutionQueueItems.SingleAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            Assert.Equal(UseCaseHttpStatus.Conflict, (await service.MoveAsync(source.PublicId, request)).Status);
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == queue.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 19), timeout.Token));
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Single(await db.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
