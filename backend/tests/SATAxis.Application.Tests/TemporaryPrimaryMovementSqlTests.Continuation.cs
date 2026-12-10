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
    public async Task PermanentMovementsCanContinueAndReturnOnlyToTheLatestOrigin()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        Guid firstAssignment;
        Guid firstPair;
        Guid thirdPair;
        await using (var db = fixture.CreateContext())
        {
            var original = await db.PersonOrganizationalAssignments.SingleAsync();
            firstAssignment = original.PublicId;
            var pair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == original.OrganizationUnitPositionId);
            firstPair = pair.PublicId;
            var position = new Position { Code = "MOV-C", Name = "Tercera Posición" };
            db.Add(position);
            await db.SaveChangesAsync();
            var third = new OrganizationUnitPosition { OrganizationUnitId = pair.OrganizationUnitId, PositionId = position.Id };
            db.Add(third);
            await db.SaveChangesAsync();
            thirdPair = third.PublicId;
        }

        var secondAssignment = await ApplyPermanentContinuationAsync(fixture, clock, firstAssignment, seed.Target);
        var thirdAssignment = await ApplyPermanentContinuationAsync(fixture, clock, secondAssignment, thirdPair);
        clock.Now = clock.Now.AddMinutes(17).AddSeconds(13);
        Guid returnedAssignment;
        await using (var db = fixture.CreateContext())
        {
            var movements = await Service(db, clock).GetMovementsAsync(seed.Person);
            var current = Assert.Single(movements.Where(x => x.CanCompensate));
            Assert.Equal(secondAssignment, current.SourceAssignmentId);
            Assert.Equal(thirdAssignment, current.TargetAssignmentId);
            var plan = await db.PersonOrganizationalMovements.SingleAsync(x => x.PublicId == current.Id);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(plan.PublicId,
                new(Convert.ToBase64String(plan.RowVersion), "Retorno a la segunda Posición"))).Status);
            var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock)
                .ApplyPlanCancellationByInternalIdAsync(plan.TargetAssignmentId, queueId)).Status);
            await CompleteContinuationCommandAsync(db, queueId);
            await CompleteContinuationCommandAsync(db, plan.PreparationQueueItemId);
        }
        await using (var db = fixture.CreateContext())
        {
            var periods = await db.PersonOrganizationalAssignments.OrderBy(x => x.ValidFrom).ToArrayAsync();
            Assert.Equal(4, periods.Length);
            Assert.All(periods.Take(3), x => Assert.NotNull(x.ValidTo));
            Assert.Equal(periods[1].OrganizationUnitPositionId, periods[3].OrganizationUnitPositionId);
            Assert.Equal(periods[1].Id, periods[3].ContinuationOfAssignmentId);
            Assert.Equal(clock.Now, periods[3].ValidFrom);
            Assert.Null(periods[3].ValidTo);
            returnedAssignment = periods[3].PublicId;
            Assert.DoesNotContain(await Service(db, clock).GetMovementsAsync(seed.Person), x => x.CanCompensate);
            var firstMove = await db.PersonOrganizationalMovements.OrderBy(x => x.Id).FirstAsync();
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, clock).CancelMovementAsync(firstMove.PublicId,
                new(Convert.ToBase64String(firstMove.RowVersion), "No se deshace el historial"))).Status);
        }

        var backToFirst = await ApplyPermanentContinuationAsync(fixture, clock, returnedAssignment, firstPair);
        await using var verification = fixture.CreateContext();
        var active = await verification.PersonOrganizationalAssignments.SingleAsync(x => x.ValidTo == null);
        Assert.Equal(backToFirst, active.PublicId);
        Assert.Equal(5, await verification.PersonOrganizationalAssignments.CountAsync());
        Assert.Equal(3, await verification.PersonOrganizationalMovements.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PermanentMovementDestinationCanCloseAndCancelItsScheduledClosure()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        Guid originalId;
        await using (var db = fixture.CreateContext())
            originalId = (await db.PersonOrganizationalAssignments.SingleAsync()).PublicId;
        var destinationId = await ApplyPermanentContinuationAsync(fixture, clock, originalId, seed.Target);
        var end = clock.Now.AddHours(2).AddSeconds(29);
        await using (var db = fixture.CreateContext())
        {
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.PublicId == destinationId);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CloseAsync(target.PublicId, new(end, "Finalización de prueba"))).Status);
            var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Delete);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyCloseByInternalIdAsync(target.Id, end, queueId)).Status);
            await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
        }
        await using (var db = fixture.CreateContext())
        {
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.PublicId == destinationId);
            Assert.Equal(end, target.ValidTo);
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            Assert.False(Assert.Single(await Service(db, clock).GetMovementsAsync(seed.Person)).CanCompensate);
            Assert.True(Assert.Single(await Service(db, clock).GetMovementsAsync(seed.Person)).IsCurrent);
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
                new(Convert.ToBase64String(movement.RowVersion), "Resolver primero la finalización", end.AddMinutes(-1)))).Status);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelClosureAsync(target.PublicId,
                new(Convert.ToBase64String(target.RowVersion), "Continúa la Posición actual"))).Status);
            var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(target.Id, queueId)).Status);
            await CompleteContinuationCommandAsync(db, queueId);
        }
        clock.Now = clock.Now.AddMinutes(19);
        await using (var db = fixture.CreateContext())
        {
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.PublicId == destinationId);
            Assert.Null(target.ValidTo);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CloseAsync(target.PublicId, new(clock.Now, "Finalización de prueba"))).Status);
            var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Delete);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyCloseByInternalIdAsync(target.Id, clock.Now, queueId)).Status);
            await CompleteContinuationCommandAsync(db, queueId);
        }
        await using var verification = fixture.CreateContext();
        Assert.Equal(clock.Now, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.PublicId == destinationId)).ValidTo);
        Assert.Empty(await verification.PersonOrganizationalAssignments.Where(x => x.ValidTo == null).ToArrayAsync());
        Assert.DoesNotContain(await Service(verification, clock).GetMovementsAsync(seed.Person), x => x.CanCompensate);
        Assert.Equal(2, await verification.PersonOrganizationalAssignments.CountAsync());
    }

    private static async Task<Guid> ApplyPermanentContinuationAsync(PartialUpdateSqlFixture fixture,
        MovementClock clock, Guid sourceId, Guid targetPair)
    {
        await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync(x => x.PublicId == sourceId);
        var start = clock.Now.AddHours(1).AddSeconds(17);
        var response = await Service(db, clock).MoveAsync(source.PublicId,
            new(targetPair, start, RowVersion: Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba"));
        Assert.True(response.Status == UseCaseHttpStatus.Created, System.Text.Json.JsonSerializer.Serialize(response.Value));
        var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Move);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
        await CompleteContinuationCommandAsync(db, queueId);
        clock.Now = start.AddMinutes(1);
        return (await db.PersonOrganizationalAssignments.SingleAsync(x => x.ValidTo == null)).PublicId;
    }

    private static async Task<long> ClaimContinuationCommandAsync(SataxisDbContext db, string operation)
    {
        var queue = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.OperationType == operation && x.Status != ExecutionQueueStatuses.Completed && x.Status != ExecutionQueueStatuses.Cancelled);
        var response = await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()).ApplyNowAsync(new([queue.PublicId]));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync("prueba-continuidad", TimeSpan.FromMinutes(5));
        Assert.True(claimed?.Id == queue.Id, string.Join("; ", await db.ExecutionQueueItems.AsNoTracking()
            .Select(x => x.JobType + ": " + x.Status + " / " + x.WaitingReasonCode + " / " + x.ProgressMessage + " / " + x.ErrorMessage).ToArrayAsync()));
        return queue.Id;
    }

    private static async Task CompleteContinuationCommandAsync(SataxisDbContext db, long queueId, bool completeTransitions = true)
    {
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(queueId, new(true, "{}", string.Empty));
        // Este fixture acredita el ciclo persistido. La ejecución física de accesos tiene sus propios casos.
        if (completeTransitions)
            foreach (var transition in await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == queueId
                && x.Status != ExecutionQueueStatuses.Cancelled).ToArrayAsync())
                await new ExecutionQueueService(db).CompleteByInternalIdAsync(transition.Id, new(true, "{}", string.Empty));
        await db.SaveChangesAsync();
    }
}
