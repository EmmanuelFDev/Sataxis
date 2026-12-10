using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ActiveMovementCompensationPreservesWorkedHistoryAndCancelsOnlyItsTransitions()
        => VerifyActiveCompensationAsync(true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PermanentMovementCompensationPreservesWorkedHistory()
        => VerifyActiveCompensationAsync(false);

    private async Task VerifyActiveCompensationAsync(bool temporary)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        var start = clock.Now.AddHours(1);
        var end = start.AddHours(5);
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).MoveAsync(source.PublicId,
                new(seed.Target, start, temporary, temporary ? end : null, Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba"))).Status);
            var queueId = await RunningAsync(db, ExecutionOperationTypes.Move);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId)).Status = ExecutionQueueStatuses.Completed;
            db.ExecutionQueueItems.Add(new ExecutionQueueItem { EntityType = "TrabajoAjeno", JobType = "TrabajoAjeno",
                Status = ExecutionQueueStatuses.Scheduled, AvailableAt = end });
            await db.SaveChangesAsync();
        }
        clock.Now = start.AddHours(2).AddSeconds(17);
        await using (var db = fixture.CreateContext())
        {
            var plan = await db.PersonOrganizationalMovements.SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(plan.PublicId,
                new(Convert.ToBase64String(plan.RowVersion), "Retorno anticipado"))).Status);
            var cancellationId = await RunningAsync(db, ExecutionOperationTypes.UpdateAttributes);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(plan.TargetAssignmentId, cancellationId)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(plan.TargetAssignmentId, cancellationId)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var plan = await db.PersonOrganizationalMovements.SingleAsync();
            Assert.Equal(clock.Now, plan.CompensatedAt);
            var periods = await db.PersonOrganizationalAssignments.OrderBy(x => x.ValidFrom).ToArrayAsync();
            Assert.Equal(3, periods.Length);
            Assert.Equal(start, periods[0].ValidTo);
            Assert.Equal(start, periods[1].ValidFrom);
            Assert.Equal(clock.Now, periods[1].ValidTo);
            Assert.Equal(clock.Now, periods[2].ValidFrom);
            Assert.Equal(periods[0].Id, periods[2].ContinuationOfAssignmentId);
            Assert.Equal(temporary ? 4 : 3, await db.PersonOrganizationalAssignments.IgnoreQueryFilters().CountAsync());
            Assert.Equal(ExecutionQueueStatuses.Scheduled, (await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "TrabajoAjeno")).Status);
            Assert.Equal(temporary ? 2 : 1, await db.ExecutionQueueItems.CountAsync(x => x.ParentExecutionQueueItemId == plan.PreparationQueueItemId && x.Status == ExecutionQueueStatuses.Cancelled));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EntirelyExpiredMovementNeverCreatesDestinationOrAccessTransitions()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            var start = clock.Now.AddHours(1);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).MoveAsync(source.PublicId,
                new(seed.Target, start, true, start.AddMinutes(5), Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba"))).Status);
            var queueId = await RunningAsync(db, ExecutionOperationTypes.Move);
            clock.Now = start.AddMinutes(6);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
        }
        await using var verification = fixture.CreateContext();
        Assert.Null((await verification.PersonOrganizationalAssignments.SingleAsync()).ValidTo);
        Assert.Empty(await verification.PersonOrganizationalMovements.ToArrayAsync());
        Assert.Single(await verification.ExecutionQueueItems.ToArrayAsync());
        Assert.NotNull((await verification.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateAndGovernedScheduledClosuresCanBeCancelledAfterPreparationCompletes()
    {
        foreach (var immediate in new[] { true, false })
        {
            await using var fixture = new PartialUpdateSqlFixture();
            await fixture.InitializeAsync();
            await SeedAsync(fixture);
            var end = DateTimeOffset.UtcNow.AddDays(2).AddSeconds(13);
            await using (var db = fixture.CreateContext())
            {
                if (immediate)
                {
                    db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "CLOSE", Name = "Cierre inmediato",
                        EntityType = nameof(Person), OperationType = ExecutionOperationTypes.RemoveOrganizationalAssignment,
                        ExecutionMode = ActionExecutionModes.Immediate, RequiredApprovalCount = 0, Status = GovernancePolicyStatuses.Active });
                    await db.SaveChangesAsync();
                }
                var source = await db.PersonOrganizationalAssignments.SingleAsync();
                var response = await Service(db).CloseAsync(source.PublicId, new(end, "Finalización de prueba"));
                Assert.Equal(immediate ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.Created, response.Status);
                if (!immediate)
                {
                    var queueId = await RunningAsync(db, ExecutionOperationTypes.Delete);
                    Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyCloseByInternalIdAsync(source.Id, end, queueId)).Status);
                    (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId)).Status = ExecutionQueueStatuses.Completed;
                    await db.SaveChangesAsync();
                }
            }
            await using (var db = fixture.CreateContext())
            {
                var source = await db.PersonOrganizationalAssignments.SingleAsync();
                Assert.Equal(end, source.ValidTo);
                Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).CancelClosureAsync(source.PublicId,
                    new(Convert.ToBase64String(source.RowVersion), "Cancelar cierre programado"))).Status);
                var queueId = await RunningAsync(db, ExecutionOperationTypes.UpdateAttributes);
                Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyPlanCancellationByInternalIdAsync(source.Id, queueId)).Status);
                await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
            }
            await using var verification = fixture.CreateContext();
            Assert.Null((await verification.PersonOrganizationalAssignments.SingleAsync()).ValidTo);
            Assert.All(await verification.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.AccessModelReconciliation).ToArrayAsync(),
                x => Assert.Equal(ExecutionQueueStatuses.Cancelled, x.Status));
            var preservedSource = await verification.PersonOrganizationalAssignments.SingleAsync();
            Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(verification,
                nameof(PersonOrganizationalAssignment), new Dictionary<long, Guid> { [preservedSource.Id] = preservedSource.PublicId }));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CancellingAnInitialSecondaryEndKeepsItsScheduledStartAndThePrimaryUntouched()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var start = DateTimeOffset.UtcNow.AddHours(1).ToOffset(TimeSpan.FromHours(-3));
        var end = start.AddHours(2).AddSeconds(17);
        long secondaryId;
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).CreateAsync(new(seed.Person, seed.Target, false, start, end))).Status);
            var creationId = await RunningAsync(db, ExecutionOperationTypes.AssignRelation, nameof(Person));
            await Service(db).ApplyDefinitionByInternalTaskIdAsync(creationId);
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == creationId)).Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            var secondary = await db.PersonOrganizationalAssignments.SingleAsync(x => !x.IsPrimary);
            secondaryId = secondary.Id;
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).CancelClosureAsync(secondary.PublicId,
                new(Convert.ToBase64String(secondary.RowVersion), "Cancelar el fin inicial"))).Status);
            var queueId = await RunningAsync(db, ExecutionOperationTypes.UpdateAttributes);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyPlanCancellationByInternalIdAsync(secondary.Id, queueId)).Status);
        }
        await using var verification = fixture.CreateContext();
        var persisted = await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == secondaryId);
        Assert.Null(persisted.ValidTo);
        Assert.Equal(start, persisted.ValidFrom);
        Assert.False(persisted.IsPrimary);
        Assert.Null((await verification.PersonOrganizationalAssignments.SingleAsync(x => x.IsPrimary)).ValidTo);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await verification.ExecutionQueueItems.SingleAsync(x =>
            x.EntityId == secondaryId && x.OperationType == ExecutionOperationTypes.AssignRelation)).Status);
    }

    private sealed class MovementClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
