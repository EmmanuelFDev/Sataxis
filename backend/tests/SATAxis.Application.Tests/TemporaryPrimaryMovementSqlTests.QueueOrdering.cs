using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementCancellationBypassesOnlyItsPlanAndPreservesRunningReservations()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long cancelId, startId, unrelatedId;
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            var start = DateTimeOffset.UtcNow.AddDays(2);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).MoveAsync(source.PublicId,
                new(seed.Target, start, true, start.AddHours(2), Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba"))).Status);
            var preparation = await RunningAsync(db, ExecutionOperationTypes.Move);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyMovementByInternalIdAsync(source.Id, preparation)).Status);
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == preparation)).Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            var plan = await db.PersonOrganizationalMovements.SingleAsync();
            var transition = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == preparation && x.AvailableAt == start);
            startId = transition.Id;
            // Otro trabajo del mismo destino, sin pertenecer al movimiento que se cancela.
            var unrelated = await new ExecutionQueueService(db).EnqueueAsync(new(ExecutionQueueTypes.AccessModelReconciliation,
                EntityType: nameof(PersonOrganizationalAssignment), InternalEntityId: plan.TargetAssignmentId,
                AvailableAt: start, OperationType: ExecutionOperationTypes.UpdateAttributes));
            unrelatedId = unrelated.Id;
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).CancelMovementAsync(plan.PublicId,
                new(Convert.ToBase64String(plan.RowVersion), "Verificar exclusión de trabajos ajenos"))).Status);
            var cancellation = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
                && x.OperationType == ExecutionOperationTypes.UpdateAttributes);
            cancelId = cancellation.Id;
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser())
                .ApplyNowAsync(new([cancellation.PublicId]))).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Null(await new ExecutionQueueService(db).ClaimNextAsync("prueba-cancelacion", TimeSpan.FromMinutes(5)));
            db.ChangeTracker.Clear();
            Assert.Equal(unrelatedId, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == cancelId)).WaitingForExecutionQueueItemId);
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == unrelatedId)).Status = ExecutionQueueStatuses.Completed;
            var transition = await db.ExecutionQueueItems.SingleAsync(x => x.Id == startId);
            transition.Status = ExecutionQueueStatuses.Running;
            transition.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Null(await new ExecutionQueueService(db).ClaimNextAsync("prueba-cancelacion", TimeSpan.FromMinutes(5)));
            db.ChangeTracker.Clear();
            Assert.Equal(startId, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == cancelId)).WaitingForExecutionQueueItemId);
            var transition = await db.ExecutionQueueItems.SingleAsync(x => x.Id == startId);
            transition.Status = ExecutionQueueStatuses.Scheduled;
            transition.LockedUntil = null;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var claimed = await new ExecutionQueueService(db).ClaimNextAsync("prueba-cancelacion", TimeSpan.FromMinutes(5));
            Assert.NotNull(claimed);
            Assert.Equal(cancelId, claimed.Id);
        }
        await using var verification = fixture.CreateContext();
        Assert.Equal(ExecutionQueueStatuses.Running, (await verification.ExecutionQueueItems.SingleAsync(x => x.Id == cancelId)).Status);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await verification.ExecutionQueueItems.SingleAsync(x => x.Id == startId)).Status);
    }
}
