using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentMovementPlansLeaveOnlyOneApprovedTimelineProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var first = fixture.CreateContext();
        var gate = new PersonLockGate();
        await using var second = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(gate).Options);
        var source = await first.PersonOrganizationalAssignments.SingleAsync();
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var request = new MovePersonOrganizationalAssignmentRequest(seed.Target, start, true, start.AddHours(1),
            Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba");
        await first.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await first.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(first).MoveAsync(source.PublicId, request)).Status);
            var competing = Service(second).MoveAsync(source.PublicId, request);
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await transaction.CommitAsync();
            Assert.Equal(UseCaseHttpStatus.Conflict, (await competing).Status);
        });
        await using var verification = fixture.CreateContext();
        Assert.Single(await verification.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Single(await verification.ExecutionQueueItems.Where(x => x.OperationType == ExecutionOperationTypes.Move).ToArrayAsync());
        Assert.Null((await verification.PersonOrganizationalAssignments.SingleAsync()).ValidTo);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerClaimWinsAgainstConcurrentCancellationWithoutChangingTheTimeline()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long cancellationId, transitionId, targetId;
        var start = DateTimeOffset.UtcNow.AddDays(2);
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).MoveAsync(source.PublicId,
                new(seed.Target, start, true, start.AddHours(2), Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba"))).Status);
            var queueId = await RunningAsync(db, ExecutionOperationTypes.Move);
            await Service(db).ApplyMovementByInternalIdAsync(source.Id, queueId);
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId)).Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            targetId = movement.TargetAssignmentId;
            transitionId = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == queueId).OrderBy(x => x.Id).Select(x => x.Id).FirstAsync();
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).CancelMovementAsync(movement.PublicId,
                new(Convert.ToBase64String(movement.RowVersion), "Carrera de cancelación"))).Status);
            cancellationId = await RunningAsync(db, ExecutionOperationTypes.UpdateAttributes);
        }
        var gate = new CancellationReadGate();
        await using var cancellation = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(gate).Options);
        await using var claim = fixture.CreateContext();
        await claim.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await claim.Database.BeginTransactionAsync();
            await claim.Database.ExecuteSqlInterpolatedAsync($"UPDATE sataxis.ExecutionQueueItem SET Status=N'Running' WHERE Id={transitionId} AND Status=N'Scheduled'");
            var applying = Service(cancellation).ApplyPlanCancellationByInternalIdAsync(targetId, cancellationId);
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await transaction.CommitAsync();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => applying);
            Assert.Contains("ejecutándose", failure.Message);
        });
        await using var verification = fixture.CreateContext();
        Assert.Equal(3, await verification.PersonOrganizationalAssignments.CountAsync());
        Assert.Null((await verification.PersonOrganizationalMovements.SingleAsync()).CancelledAt);
        Assert.Equal(ExecutionQueueStatuses.Running, (await verification.ExecutionQueueItems.SingleAsync(x => x.Id == transitionId)).Status);
        Assert.Null((await verification.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == cancellationId)).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentScheduledReturnsLeaveOnlyOneProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: false);
        await using var first = fixture.CreateContext();
        var gate = new PersonLockGate();
        await using var second = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(gate).Options);
        var movement = await first.PersonOrganizationalMovements.SingleAsync();
        var request = new CancelOrganizationalPlanRequest(Convert.ToBase64String(movement.RowVersion), "Vuelta concurrente", clock.Now.AddHours(1));
        await first.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await first.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(first, clock).CancelMovementAsync(movement.PublicId, request)).Status);
            var competing = Service(second, clock).CancelMovementAsync(movement.PublicId, request);
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await transaction.CommitAsync();
            Assert.Equal(UseCaseHttpStatus.Conflict, (await competing).Status);
        });
        await using var verification = fixture.CreateContext();
        Assert.Single(await verification.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.OperationType == ExecutionOperationTypes.UpdateAttributes).ToArrayAsync());
        Assert.Null((await verification.PersonOrganizationalMovements.SingleAsync()).CompensatedAt);
        Assert.Equal(2, await verification.PersonOrganizationalAssignments.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerClaimWinsAgainstConcurrentScheduledReturnCancellation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: false);
        var at = clock.Now.AddHours(1).AddSeconds(19);
        var returnId = await ScheduleReturnAsync(fixture, clock, at);
        long cancellationId, transitionId, targetId;
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            targetId = movement.TargetAssignmentId;
            transitionId = await db.ExecutionQueueItems.Where(x => x.EntityId == returnId
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation).Select(x => x.Id).SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
                new(Convert.ToBase64String(movement.RowVersion), "Cancelar antes del retorno"))).Status);
            cancellationId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
        }
        var gate = new CancellationReadGate();
        await using var cancellation = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(gate).Options);
        await using var claim = fixture.CreateContext();
        await claim.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await claim.Database.BeginTransactionAsync();
            Assert.Equal(1, await claim.Database.ExecuteSqlInterpolatedAsync($"UPDATE sataxis.ExecutionQueueItem SET Status=N'Running' WHERE Id={transitionId} AND Status=N'Scheduled'"));
            var applying = Service(cancellation, clock).ApplyPlanCancellationByInternalIdAsync(targetId, cancellationId);
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await transaction.CommitAsync();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => applying);
            Assert.Contains("ejecutándose", failure.Message);
        });
        await using var verification = fixture.CreateContext();
        Assert.Equal(at, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == targetId)).ValidTo);
        Assert.Equal(returnId, (await verification.PersonOrganizationalMovements.SingleAsync()).ReturnAssignmentId);
        Assert.NotNull((await verification.PersonOrganizationalMovements.SingleAsync()).CompensatedAt);
        Assert.Equal(3, await verification.PersonOrganizationalAssignments.CountAsync());
        Assert.Null((await verification.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == cancellationId)).AppliedAt);
    }

    private sealed class CancellationReadGate : DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            var where = command.CommandText.IndexOf("WHERE", StringComparison.Ordinal);
            if (where >= 0 && command.CommandText[where..].Contains("EntityId", StringComparison.Ordinal)
                && command.Parameters.Cast<DbParameter>().Any(x => x.ParameterName.Contains("assignmentIds", StringComparison.Ordinal))) Started.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class PersonLockGate : DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal)
                && (command.CommandText.Contains("SATAxis.ExecutionQueue.ModelRegistration", StringComparison.Ordinal)
                    || command.Parameters.Cast<DbParameter>().Any(x => x.Value?.ToString()?.StartsWith("SATAxis:PersonFunctions:Person:", StringComparison.Ordinal) == true)))
                Started.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }
}
