using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class RegistrationReservationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalRegistrationDoesNotBlockAnIndependentModelWhileItsTransactionRemainsOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var writer = fixture.CreateContext();
        var role = new AgileRole { Code = "RES-ROLE", Name = "Rol independiente" };
        writer.Add(role); await writer.SaveChangesAsync();
        var entered = Signal(); var release = Signal();
        var probe = new CommandProbe();
        await using var independent = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(probe).Options);
        Task? request = null;
        var holding = SataxisEfTransaction.ExecuteAsync(writer, async ct =>
        {
            await RegisterTechnicalAsync(writer, ["account:test-a"], ct);
            entered.SetResult(); await release.Task;
        }, isolationLevel: IsolationLevel.Serializable);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            request = SataxisEfTransaction.ExecuteAsync(independent, async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(independent, ct, retryBeforeBusiness: true);
                return await ExecutionQueueModelRegistration.RegisterNewAsync(independent,
                    new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgileRoleModelApplication, EntityType = nameof(AgileRole),
                        EntityId = role.Id, OperationType = ExecutionOperationTypes.Deactivate }, [], null, "{}", ct);
            }, isolationLevel: IsolationLevel.Serializable);
            try { await request.WaitAsync(TimeSpan.FromSeconds(8)); }
            catch (TimeoutException) { throw new TimeoutException("El registro independiente quedó esperando en: " + probe.LastCommand); }
            Assert.False(holding.IsCompleted);
        }
        finally { release.TrySetResult(); await holding; if (request is not null) await request; }
        await using var verify = fixture.CreateContext();
        Assert.Equal(2, await verify.ExecutionQueueItems.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OppositeResourceListsKeepCanonicalReservationsAndUniqueSequences()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var entered = Signal(); var release = Signal();
        await using var first = fixture.CreateContext();
        var holder = SataxisEfTransaction.ExecuteAsync(first, async ct =>
        {
            await ExecutionQueueModelRegistration.ReserveDeclaredResourcesAsync(first,
                [new("account:test-b", "Cuenta B"), new("account:test-a", "Cuenta A")], ct);
            await RegisterTechnicalAsync(first, ["account:test-b"], ct);
            await RegisterTechnicalAsync(first, ["account:test-a"], ct);
            entered.SetResult(); await release.Task;
        }, isolationLevel: IsolationLevel.Serializable);
        Task? contender = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using var second = fixture.CreateContext();
            contender = SataxisEfTransaction.ExecuteAsync(second, async ct =>
            {
                await ExecutionQueueModelRegistration.ReserveDeclaredResourcesAsync(second,
                    [new("account:test-a", "Cuenta A"), new("account:test-b", "Cuenta B")], ct);
                await RegisterTechnicalAsync(second, ["account:test-a"], ct);
                await RegisterTechnicalAsync(second, ["account:test-b"], ct);
            }, isolationLevel: IsolationLevel.Serializable);
            await Task.Delay(100);
            Assert.False(contender.IsCompleted);
            release.SetResult();
            await contender.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); await holder; if (contender is not null) await contender; }
        await using var verify = fixture.CreateContext();
        foreach (var key in new[] { "account:test-a", "account:test-b" })
            Assert.Equal(new long[] { 1, 2 }, await verify.ExecutionQueueItemResources.Where(x => x.ResourceKey == key)
                .OrderBy(x => x.ResourceSequence).Select(x => x.ResourceSequence).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExistingModelProposalIsReusedWithoutScanningUnrelatedUncommittedResources()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var first = fixture.CreateContext();
        var role = new AgileRole { Code = "RES-REUSE", Name = "Rol con solicitud existente" };
        first.Add(role); await first.SaveChangesAsync();
        ExecutionQueueItem ModelItem() => new()
        {
            JobType = ExecutionQueueTypes.AgileRoleModelApplication, EntityType = nameof(AgileRole), EntityId = role.Id,
            OperationType = ExecutionOperationTypes.Deactivate, Status = ExecutionQueueStatuses.Queued
        };
        var original = await ExecutionQueueModelRegistration.RegisterNewAsync(first, ModelItem(), [], null, "{}", CancellationToken.None);
        var entered = Signal(); var release = Signal();
        var holder = SataxisEfTransaction.ExecuteAsync(first, async ct =>
        {
            await RegisterTechnicalAsync(first, ["account:test-a"], ct);
            entered.SetResult(); await release.Task;
        }, isolationLevel: IsolationLevel.Serializable);
        await using var second = fixture.CreateContext(); Task<ExecutionQueueItem>? request = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            request = ExecutionQueueModelRegistration.RegisterNewAsync(second, ModelItem(), [], null, "{}", CancellationToken.None);
            var reused = await request.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(original.Id, reused.Id); Assert.False(holder.IsCompleted);
        }
        finally { release.TrySetResult(); await holder; if (request is not null) await request; }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AModelAndTechnicalWriterShareTheSameDeclaredResourceSequence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var first = fixture.CreateContext();
        var role = new AgileRole { Code = "RES-ROLE", Name = "Rol con recurso compartido" };
        first.Add(role); await first.SaveChangesAsync();
        var entered = Signal(); var release = Signal();
        var holder = SataxisEfTransaction.ExecuteAsync(first, async ct =>
        {
            await RegisterTechnicalAsync(first, ["account:test-a"], ct);
            entered.SetResult(); await release.Task;
        }, isolationLevel: IsolationLevel.Serializable);
        Task? request = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using var second = fixture.CreateContext();
            request = ExecutionQueueModelRegistration.RegisterNewAsync(second,
                new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgileRoleModelApplication, EntityType = nameof(AgileRole),
                    EntityId = role.Id, OperationType = ExecutionOperationTypes.Deactivate }, [],
                [new("account:test-a", "Recurso compartido de prueba")], "{}", CancellationToken.None);
            await Task.Delay(100); Assert.False(request.IsCompleted);
            release.SetResult(); await request.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); await holder; if (request is not null) await request; }
        await using var verify = fixture.CreateContext();
        Assert.Equal(new long[] { 1, 2 }, await verify.ExecutionQueueItemResources.Where(x => x.ResourceKey == "account:test-a")
            .OrderBy(x => x.ResourceSequence).Select(x => x.ResourceSequence).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalRegistrationRollbackDoesNotPublishChildrenOrConsumeAResourceSequence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await RegisterTechnicalAsync(db, ["account:test-a"], ct);
            await RegisterTechnicalAsync(db, ["account:test-a"], ct);
            throw new InvalidOperationException("Fallo de prueba antes del commit");
        }, isolationLevel: IsolationLevel.Serializable));
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItemResources.ToArrayAsync());
        await RegisterTechnicalAsync(verify, ["account:test-a"], CancellationToken.None);
        Assert.Equal(1, (await verify.ExecutionQueueItemResources.SingleAsync()).ResourceSequence);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialReservationRetriesAcquisitionWithoutReplayingTheBusinessOperation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var probe = new AcquisitionProbe(); var entered = Signal(); var release = Signal();
        await using var holder = fixture.CreateContext();
        var holding = HoldModelAsync(holder, entered, release);
        var businessRuns = 0;
        Task? request = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using var contender = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(probe).Options);
            request = SataxisEfTransaction.ExecuteAsync(contender, async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(contender, ct, retryBeforeBusiness: true);
                businessRuns++;
                contender.AgileRoles.Add(new AgileRole { Code = "RETRY-ROLE", Name = "Cambio único" });
                await contender.SaveChangesAsync(ct);
            }, isolationLevel: IsolationLevel.Serializable);
            await probe.SecondAttempt.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Assert.Equal(0, businessRuns);
            release.SetResult(); await request.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { release.TrySetResult(); await holding; if (request is not null) await request; }
        Assert.Equal(1, businessRuns); Assert.InRange(probe.Attempts, 2, 3);
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.AgileRoles.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialReservationExhaustionRemainsTypedAndDoesNotEnterBusinessCode()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var entered = Signal(); var release = Signal();
        await using var holder = fixture.CreateContext(); var holding = HoldModelAsync(holder, entered, release);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using var contender = fixture.CreateContext();
            var error = await Assert.ThrowsAsync<RegistrationReservationException>(() =>
                SataxisEfTransaction.ExecuteAsync(contender, async ct =>
                {
                    await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(contender, ct, retryBeforeBusiness: true);
                    throw new InvalidOperationException("No debe ejecutar el cambio sin reserva");
                }, isolationLevel: IsolationLevel.Serializable));
            Assert.Equal(-1, error.SqlReturnCode); Assert.True(error.CanRetry);
            Assert.True(error.BeforeBusiness);
            Assert.True(new ExecutionFailureClassifier().Classify(error).Retryable);
            Assert.InRange(error.Attempts, 1, 3); Assert.InRange(error.WaitedMilliseconds, 4000, 6500);
        }
        finally { release.TrySetResult(); await holding; }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UserCancellationDoesNotBecomeAnAutomaticRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var entered = Signal(); var release = Signal();
        await using var holder = fixture.CreateContext(); var holding = HoldModelAsync(holder, entered, release);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using var contender = fixture.CreateContext(); using var cancel = new CancellationTokenSource(150);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SataxisEfTransaction.ExecuteAsync(contender,
                ct => ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(contender, ct, retryBeforeBusiness: true),
                cancel.Token, IsolationLevel.Serializable));
        }
        finally { release.TrySetResult(); await holding; }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ResourceReservationBudgetStopsWaitingWithoutPublishingChildren()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var entered = Signal(); var release = Signal();
        await using var holder = fixture.CreateContext();
        var holding = SataxisEfTransaction.ExecuteAsync(holder, async ct =>
        {
            await ExecutionQueueModelRegistration.ReserveDeclaredResourcesAsync(holder,
                [new("account:test-a", "Cuenta reservada")], ct);
            entered.SetResult(); await release.Task;
        }, isolationLevel: IsolationLevel.Serializable);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using var contender = fixture.CreateContext();
            var error = await Assert.ThrowsAsync<RegistrationReservationException>(() =>
                SataxisEfTransaction.ExecuteAsync(contender, async ct =>
                {
                    await ExecutionQueueModelRegistration.ReserveDeclaredResourcesAsync(contender,
                        [new("account:test-a", "Cuenta A"), new("account:test-b", "Cuenta B")], ct);
                    await RegisterTechnicalAsync(contender, ["account:test-a"], ct);
                }, isolationLevel: IsolationLevel.Serializable));
            Assert.Equal(-1, error.SqlReturnCode); Assert.True(error.CanRetry);
            Assert.InRange(error.WaitedMilliseconds, 14000, 18000);
        }
        finally { release.TrySetResult(); await holding; }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AnApplicationLockDeadlockRollsBackTheLoserWithoutRetryingInsideItsTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var firstReady = Signal(); var secondReady = Signal();
        var results = await Task.WhenAll(AttemptAsync("A", "B", firstReady, secondReady),
            AttemptAsync("B", "A", secondReady, firstReady)).WaitAsync(TimeSpan.FromSeconds(20));
        var failure = Assert.Single(results.OfType<RegistrationReservationException>());
        Assert.Equal(-3, failure.SqlReturnCode); Assert.Equal(1, failure.Attempts); Assert.True(failure.CanRetry);
        Assert.Single(results.Where(result => result is null));
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.AgileRoles.ToArrayAsync());

        async Task<RegistrationReservationException?> AttemptAsync(string initial, string next,
            TaskCompletionSource ready, TaskCompletionSource other)
        {
            await using var db = fixture.CreateContext();
            try
            {
                await SataxisEfTransaction.ExecuteAsync(db, async ct =>
                {
                    await RegistrationSqlLock.AcquireAsync(db, "SATAxis.ReservaPrueba." + initial, ct);
                    ready.SetResult(); await other.Task;
                    await RegistrationSqlLock.AcquireAsync(db, "SATAxis.ReservaPrueba." + next, ct);
                    db.AgileRoles.Add(new AgileRole { Code = "DEADLOCK-" + initial, Name = "Único cambio confirmado" });
                    await db.SaveChangesAsync(ct);
                }, isolationLevel: IsolationLevel.Serializable);
                return null;
            }
            catch (RegistrationReservationException error) { return error; }
        }
    }

    private static Task HoldModelAsync(SataxisDbContext db, TaskCompletionSource entered, TaskCompletionSource release)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            entered.SetResult(); await release.Task;
        }, isolationLevel: IsolationLevel.Serializable);

    private static Task<ExecutionQueueItem> RegisterTechnicalAsync(SataxisDbContext db, string[] keys, CancellationToken ct)
        => ExecutionQueueModelRegistration.RegisterResourceConstrainedAsync(db,
            new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution, EntityType = nameof(AccessRemediationTask) },
            keys.Select(key => new ExecutionQueueResourceDescriptor(key, "Recurso de laboratorio")).ToArray(), ct);

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal sealed class CommandProbe : DbCommandInterceptor
    {
        internal string LastCommand { get; private set; } = "";
        internal string LastOrigin { get; private set; } = "";
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { LastCommand = command.CommandText; return ValueTask.FromResult(result); }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            LastCommand = command.CommandText;
            if (LastCommand.Contains("AS [ParentId]", StringComparison.Ordinal))
                LastOrigin = new System.Diagnostics.StackTrace(true).ToString();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class AcquisitionProbe : DbCommandInterceptor
    {
        internal int Attempts { get; private set; }
        internal TaskCompletionSource SecondAttempt { get; } = Signal();
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SATAxis.ExecutionQueue.ModelRegistration", StringComparison.Ordinal))
            { Attempts++; if (Attempts == 2) SecondAttempt.TrySetResult(); }
            return ValueTask.FromResult(result);
        }
    }
}
