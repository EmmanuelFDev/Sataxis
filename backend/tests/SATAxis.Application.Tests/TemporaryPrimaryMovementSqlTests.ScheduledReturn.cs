using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScheduledPermanentReturnCanBeCancelledWithoutChangingCurrentPosition()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: false);
        var at = clock.Now.AddHours(2).AddSeconds(37).ToOffset(TimeSpan.FromHours(-3));
        var returnId = await ScheduleReturnAsync(fixture, clock, at);
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId);
            var dto = Assert.Single(await Service(db, clock).GetMovementsAsync(seed.Person));
            Assert.True(dto.CanCancelReturn); Assert.False(dto.CanCompensate); Assert.Null(dto.CompensatedAt);
            Assert.Equal(at, dto.EffectiveReturnAt); Assert.Equal(at, target.ValidTo);
            Assert.Equal(target.Id, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.ValidFrom <= clock.Now
                && (!x.ValidTo.HasValue || x.ValidTo > clock.Now))).Id);
            var transition = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(PersonOrganizationalAssignment)
                && x.EntityId == returnId && x.JobType == ExecutionQueueTypes.AccessModelReconciliation);
            Assert.Equal(at, transition.AvailableAt); Assert.Equal(ExecutionQueueStatuses.Scheduled, transition.Status);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
                new(Convert.ToBase64String(movement.RowVersion), "Continuar en destino"))).Status);
            var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(target.Id, queueId)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(target.Id, queueId)).Status);
            await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
        }
        await using (var verification = fixture.CreateContext())
        {
            var movement = await verification.PersonOrganizationalMovements.SingleAsync();
            Assert.Null(movement.CompensatedAt); Assert.Null(movement.ReturnAssignmentId);
            Assert.Null((await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId)).ValidTo);
            Assert.True((await verification.PersonOrganizationalAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == returnId)).IsDeleted);
            Assert.Equal(2, await verification.PersonOrganizationalAssignments.CountAsync());
            var dto = Assert.Single(await Service(verification, clock).GetMovementsAsync(seed.Person));
            Assert.True(dto.CanCompensate); Assert.False(dto.CanCancelReturn);
            Assert.Null(dto.EffectiveReturnAt);
        }
        // Una nueva vuelta usa otra continuación; conserva el plan cancelado como evidencia.
        var newReturnId = await ScheduleReturnAsync(fixture, clock, at.AddMinutes(17));
        Assert.NotEqual(returnId, newReturnId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScheduledTemporaryReturnCancellationPreservesOriginalDeadline()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: true);
        long originalReturnId;
        DateTimeOffset originalEnd;
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            originalReturnId = movement.ReturnAssignmentId!.Value;
            originalEnd = movement.RequestedReturnAt!.Value;
        }
        var earlyReturnId = await ScheduleReturnAsync(fixture, clock, clock.Now.AddHours(1).AddSeconds(19));
        long cancellationId;
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            Assert.Equal(originalEnd, movement.RequestedReturnAt);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
                new(Convert.ToBase64String(movement.RowVersion), "Conservar el plazo temporal original"))).Status);
            var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
            cancellationId = queueId;
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, queueId)).Status);
            await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
        }
        await using var verification = fixture.CreateContext();
        var persisted = await verification.PersonOrganizationalMovements.SingleAsync();
        Assert.Null(persisted.CompensatedAt);
        Assert.NotEqual(originalReturnId, persisted.ReturnAssignmentId);
        Assert.NotEqual(earlyReturnId, persisted.ReturnAssignmentId);
        Assert.Equal(originalEnd, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == persisted.TargetAssignmentId)).ValidTo);
        var restored = await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == persisted.ReturnAssignmentId);
        Assert.Equal(originalEnd, restored.ValidFrom); Assert.Equal(persisted.SourceAssignmentId, restored.ContinuationOfAssignmentId);
        Assert.Equal(3, await verification.PersonOrganizationalAssignments.CountAsync());
        Assert.All(await verification.PersonOrganizationalAssignments.IgnoreQueryFilters()
            .Where(x => x.Id == originalReturnId || x.Id == earlyReturnId).ToArrayAsync(), x => Assert.True(x.IsDeleted));
        var transition = Assert.Single(await verification.ExecutionQueueItems.Where(x =>
            x.ParentExecutionQueueItemId == cancellationId && x.Status == ExecutionQueueStatuses.Scheduled).ToArrayAsync());
        Assert.Equal(restored.Id, transition.EntityId); Assert.Equal(originalEnd, transition.AvailableAt);
        var target = await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == persisted.TargetAssignmentId);
        var states = await GovernedOperationSummaryQuery.LatestByEntityAsync(verification,
            nameof(PersonOrganizationalAssignment), new Dictionary<long, Guid> { [target.Id] = target.PublicId });
        var state = Assert.Single(states[target.Id]);
        Assert.Equal((await verification.ExecutionQueueItems.SingleAsync(x => x.Id == cancellationId)).PublicId, state.TaskId);
        Assert.Equal("OrganizationalAccessScheduled", state.PresentationState);
        Assert.DoesNotContain("cancelados", state.Summary);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScheduledReturnBecomesEffectiveAtExactBoundaryWithoutAnotherUndo()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: false);
        var at = clock.Now.AddHours(2).AddSeconds(41);
        var returnId = await ScheduleReturnAsync(fixture, clock, at);
        clock.Now = at.AddTicks(-1);
        await using (var before = fixture.CreateContext())
        {
            Assert.True(Assert.Single(await Service(before, clock).GetMovementsAsync(seed.Person)).CanCancelReturn);
            Assert.True(Assert.Single(await Service(before, clock).GetMovementsAsync(seed.Person)).IsCurrent);
            Assert.False(Assert.Single(await Service(before, clock).GetMovementsAsync(seed.Person)).HasReturned);
        }
        clock.Now = at;
        await using var db = fixture.CreateContext();
        var dto = Assert.Single(await Service(db, clock).GetMovementsAsync(seed.Person));
        Assert.False(dto.CanCancelReturn); Assert.False(dto.CanCompensate); Assert.Equal(at, dto.CompensatedAt);
        Assert.False(dto.IsCurrent);
        Assert.True(dto.HasReturned);
        Assert.Equal(returnId, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.ValidFrom <= clock.Now
            && (!x.ValidTo.HasValue || x.ValidTo > clock.Now))).Id);
        var movement = await db.PersonOrganizationalMovements.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
            new(Convert.ToBase64String(movement.RowVersion), "Ya comenzó"))).Status);
        Assert.Equal(3, await db.PersonOrganizationalAssignments.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScheduledReturnRejectsInvalidDatesAndAppliesLateWithTheActualTime()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: true);
        long queueId;
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            foreach (var invalid in new[] { clock.Now.AddSeconds(-1), movement.RequestedReturnAt!.Value, movement.RequestedReturnAt.Value.AddSeconds(1) })
                Assert.Equal(UseCaseHttpStatus.BadRequest, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
                    new(Convert.ToBase64String(movement.RowVersion), "Fecha inválida", invalid))).Status);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
                new(Convert.ToBase64String(movement.RowVersion), "Vuelta demorada por aprobación", clock.Now.AddMinutes(1)))).Status);
            queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
            clock.Now = clock.Now.AddMinutes(2);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, queueId)).Status);
        }
        await using var verification = fixture.CreateContext();
        var persisted = await verification.PersonOrganizationalMovements.SingleAsync();
        Assert.Equal(clock.Now, persisted.CompensatedAt);
        Assert.Equal(clock.Now, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == persisted.TargetAssignmentId)).ValidTo);
        Assert.Equal(clock.Now, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == persisted.ReturnAssignmentId)).ValidFrom);
        var applied = await verification.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queueId);
        Assert.NotNull(applied.AppliedAt);
        using var proposed = System.Text.Json.JsonDocument.Parse(applied.AfterJson);
        Assert.Equal(clock.Now.AddMinutes(-1), proposed.RootElement.GetProperty("ValidTo").GetDateTimeOffset());
    }

    private static async Task ApplyMovementForScheduledReturnAsync(PartialUpdateSqlFixture fixture,
        MovementClock clock, Guid targetPair, bool temporary)
    {
        await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync(x => x.IsPrimary);
        var start = clock.Now.AddHours(1).AddSeconds(13);
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).MoveAsync(source.PublicId,
            new(targetPair, start, temporary, temporary ? start.AddHours(5).AddSeconds(31) : null,
                Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba"))).Status);
        var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Move);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
        await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
        var movement = await db.PersonOrganizationalMovements.SingleAsync();
        var outbound = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == queueId && x.EntityId == movement.TargetAssignmentId);
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(outbound.Id, new(true, "{}", string.Empty));
        clock.Now = start.AddMinutes(1);
    }

    private static async Task<long> ScheduleReturnAsync(PartialUpdateSqlFixture fixture, MovementClock clock, DateTimeOffset at)
    {
        await using var db = fixture.CreateContext();
        var movement = await db.PersonOrganizationalMovements.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
            new(Convert.ToBase64String(movement.RowVersion), "Vuelta programada", at))).Status);
        var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, queueId)).Status);
        await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
        return movement.ReturnAssignmentId!.Value;
    }
}
