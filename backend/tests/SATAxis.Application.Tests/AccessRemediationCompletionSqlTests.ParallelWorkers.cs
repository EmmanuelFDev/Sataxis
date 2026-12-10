using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Scheduling;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task TwoQueueWorkersHoldOnlyTheirOwnDestinationThroughSapConfirmation()
        => AssertIndependentDestinationsAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task TwoWorkerInstancesHoldIndependentSapDestinations()
        => AssertIndependentDestinationsAsync(true);

    private static async Task AssertIndependentDestinationsAsync(bool separateWorkers, bool separateProcesses = false)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        using var left = new SapTarget();
        using var right = new SapTarget();
        var first = await ConfigureSapTaskAsync(fixture, left, false, "sapwritehold");
        var second = await ConfigureSapTaskAsync(fixture, right, false, "sapwritehold", "ZSAXRFC02");
        await using var check = fixture.CreateContext();
        var queue = new ExecutionQueueService(check, await ChangeTaskTestActor.CreateAsync(check), PartialUpdateSqlFixture.Audit(check));
        async Task SetCapacityAsync(int capacity, int seconds)
        {
            var settings = await queue.GetSettingsAsync();
            await queue.UpdateSettingsAsync(PutWorkerSettingsRequest.From(settings with
            {
                Threads = capacity, PollIntervalSeconds = seconds,
                Queues = settings.Queues.Select(x => x.QueueName == ExecutionQueueNames.IamAccess
                    ? x with { Enabled = true, MaxConcurrency = capacity } : x).ToArray()
            }));
        }

        // El primer servicio conserva un solo ejecutor hasta su siguiente lectura de configuración.
        if (separateWorkers) await SetCapacityAsync(1, 60);
        else await SetCapacityAsync(2, 1);
        var work = check.ExecutionQueueItems.Where(x => x.Id == first.QueueId || x.Id == second.QueueId);
        Assert.Equal(2, await work.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, ExecutionQueueStatuses.Queued)
            .SetProperty(x => x.LockedByWorkerName, "").SetProperty(x => x.LockedUntil, (DateTimeOffset?)null)
            .SetProperty(x => x.Attempts, 0)));
        var tasks = await check.AccessRemediationTasks.AsNoTracking().Where(x => x.Id == first.TaskId || x.Id == second.TaskId)
            .ToDictionaryAsync(x => x.Id);
        Assert.NotEqual(tasks[first.TaskId].PersonId, tasks[second.TaskId].PersonId);

        await using var services = IsolatedServices(fixture);
        using var worker = separateProcesses ? null : new ExecutionQueueWorker(services, NullLogger<ExecutionQueueWorker>.Instance);
        using var other = separateWorkers ? new ExecutionQueueWorker(services, NullLogger<ExecutionQueueWorker>.Instance) : null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(separateProcesses ? 55 : 25));
        var ct = timeout.Token;
        await using var peer = separateProcesses ? await WorkerPeer.StartAsync(check.Database.GetDbConnection().Database, ct) : null;
        if (worker is not null) await worker.StartAsync(ct);
        try
        {
            try
            {
                if (other is not null)
                {
                    await left.WaitUntilEnteredAsync();
                    Assert.Equal(0, right.Attempts);
                    await SetCapacityAsync(2, 1);
                    await other.StartAsync(ct);
                }
                await Task.WhenAll(left.WaitUntilEnteredAsync(), right.WaitUntilEnteredAsync());
            }
            catch (OperationCanceledException)
            {
                var state = await work.AsNoTracking().Select(x => new { x.Id, x.Status, x.Attempts, x.LockedByWorkerName }).ToListAsync();
                throw new TimeoutException($"No se alcanzaron ambas escrituras. {string.Join(", ", state)}");
            }
            var claimed = await work.AsNoTracking().ToArrayAsync(ct);
            Assert.All(claimed, row => Assert.Equal(ExecutionQueueStatuses.Running, row.Status));
            Assert.Equal(2, claimed.Select(x => x.LockedByWorkerName).Distinct().Count());
            if (separateWorkers)
                Assert.Equal(2, claimed.Select(x => x.LockedByWorkerName.Split('-')[^2]).Distinct().Count());
            await Blocked(first);
            await Blocked(second);
            left.Release();
            await Completed(first);
            await CanEdit(first);
            await Blocked(second);
            right.Release();
            await Completed(second);
            await CanEdit(second);
        }
        finally
        {
            left.Release();
            right.Release();
            if (worker is not null) await worker.StopAsync(CancellationToken.None);
            if (other is not null) await other.StopAsync(CancellationToken.None);
        }
        Assert.All(await work.AsNoTracking().ToListAsync(), item => Assert.Equal(1, item.Attempts));
        Assert.Equal(1, left.Attempts);
        Assert.Equal(1, right.Attempts);
        Assert.Equal(2, await check.AccessRemediationTasks.CountAsync(x =>
            (x.Id == first.TaskId || x.Id == second.TaskId) && x.Status == AccessRemediationStatuses.Verified));

        async Task Completed(Seed seed)
        {
            while (!await work.AnyAsync(x => x.Id == seed.QueueId && x.Status == ExecutionQueueStatuses.Completed, ct))
            {
                Assert.False(await work.AnyAsync(x => x.Id == seed.QueueId && x.Status == ExecutionQueueStatuses.Failed, ct));
                await Task.Delay(25, ct);
            }
        }

        async Task CanEdit(Seed seed)
        {
            await using var db = fixture.CreateContext();
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(TechnicalPermission), seed.AccessId, ct);
                await transaction.RollbackAsync(ct);
            });
        }

        async Task Blocked(Seed seed)
        {
            var conflict = await Assert.ThrowsAsync<ResourceVersionConflictException>(() => CanEdit(seed));
            Assert.Equal("DestinationVerification", conflict.ConflictCause);
            Assert.Equal(tasks[seed.TaskId].PublicId, conflict.Blocker?.Id);
        }
    }

    private static ServiceProvider IsolatedServices(PartialUpdateSqlFixture fixture) => new ServiceCollection().AddLogging()
            .AddScoped(_ => fixture.CreateContext())
            .AddScoped<IExecutionQueueService>(sp => new ExecutionQueueService(sp.GetRequiredService<SataxisDbContext>()))
            .AddSingleton<IExecutionFailureClassifier>(new ExecutionFailureClassifier())
            .AddSingleton<IRuntimeDatabaseReadinessService>(new IsolatedWorkerEnvironment())
            .AddSingleton<IScheduledExecutionCoordinator>(new IsolatedWorkerEnvironment())
            .AddScoped<IExecutionQueueJobDispatcher>(sp => new ExecutionQueueJobDispatcher(
                [new AccessImpactQueueJobHandler(SapService(sp.GetRequiredService<SataxisDbContext>()),
                    null!, null!, null!, null!, null!, null!)],
                new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance))
            .BuildServiceProvider();

    // La base temporal ya está migrada y no hay agenda externa. Reclamo, sesión,
    // heartbeat, despacho, conector y cierre usan los componentes del producto.
    private sealed class IsolatedWorkerEnvironment : IRuntimeDatabaseReadinessService, IScheduledExecutionCoordinator
    {
        public Task ValidateWorkerStartupAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ValidateTestDataAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> EnqueueDueAsync(DateTimeOffset now, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }
}
