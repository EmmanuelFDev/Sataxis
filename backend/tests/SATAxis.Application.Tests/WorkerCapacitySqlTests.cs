using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Scheduling;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed class WorkerCapacitySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task TwoRuntimeInstancesKeepDifferentOwnersAndShareTheGlobalCapacity()
    {
        await using var harness = await Harness.StartAsync(2, iamJobs: 4, paused: true);
        await harness.StartSecondRuntimeAsync();
        await WaitAsync(async () => await harness.NodeCountAsync("Paused") == 4);
        await harness.SetPausedAsync(false);
        await WaitAsync(() => harness.Dispatcher.Active == 2);
        harness.Dispatcher.ReleaseAll();
        await WaitAsync(async () => await harness.CompletedCountAsync() == 4);
        Assert.Equal(4, await harness.NodeCountAsync());
        Assert.Equal(2, harness.Dispatcher.MaximumActive);
        Assert.Equal(0, harness.Dispatcher.DuplicateExecutors);
        Assert.Equal(0, harness.Dispatcher.DuplicateJobs);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task StartupUsesPersistedCapacityInsteadOfTheFileLimit()
    {
        await using var harness = await Harness.StartAsync(12, iamJobs: 20, reportJobs: 8);
        await WaitAsync(() => harness.Dispatcher.Active == 12);
        Assert.Equal(8, harness.Dispatcher.ActiveFor(ExecutionQueueNames.IamAccess));
        Assert.Equal(4, harness.Dispatcher.ActiveFor(ExecutionQueueNames.Reports));
        Assert.Equal(12, await harness.NodeCountAsync());
        Assert.Equal(0, harness.Dispatcher.Cancellations);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task BusyWorkerGrowsBeyondBootstrapAndRespectsBothQueueLimits()
    {
        await using var harness = await Harness.StartAsync(4, iamJobs: 20, reportJobs: 8);
        await WaitAsync(() => harness.Dispatcher.Started.Count == 4);
        Assert.All(harness.Dispatcher.Started.Values, x => Assert.Equal(ExecutionQueueNames.IamAccess, x.QueueName));

        // Los cuatro handlers siguen ocupados: el crecimiento no depende del loop 1.
        await harness.SetThreadsAsync(12);
        await WaitAsync(() => harness.Dispatcher.Active == 12);
        Assert.Equal(8, harness.Dispatcher.ActiveFor(ExecutionQueueNames.IamAccess));
        Assert.Equal(4, harness.Dispatcher.ActiveFor(ExecutionQueueNames.Reports));
        Assert.Equal(12, await harness.NodeCountAsync());
        await using var check = harness.Fixture.CreateContext();
        Assert.Null(await new ExecutionQueueService(check).ClaimNextAsync("consumidor-adicional", TimeSpan.FromMinutes(10)));
        Assert.Equal(12, await check.ExecutionQueueItems.CountAsync(x => x.Status == ExecutionQueueStatuses.Running));
        Assert.Equal(0, harness.Dispatcher.Cancellations);
        Assert.All(harness.Dispatcher.Started.Values, x => Assert.False(x.Token.IsCancellationRequested));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task BusyWorkerRunsTwentyFourAccessJobsWithoutExceedingEitherQueueLimit()
    {
        await using var harness = await Harness.StartAsync(4, iamJobs: 30, reportJobs: 8, iamConcurrency: 24);
        await WaitAsync(() => harness.Dispatcher.Active == 4);
        var originalJobs = harness.Dispatcher.Started.Values.ToArray();

        await harness.SetThreadsAsync(28);
        await WaitAsync(() => harness.Dispatcher.Active == 28);
        Assert.Equal(24, harness.Dispatcher.ActiveFor(ExecutionQueueNames.IamAccess));
        Assert.Equal(4, harness.Dispatcher.ActiveFor(ExecutionQueueNames.Reports));
        Assert.Equal(28, await harness.NodeCountAsync());
        await using var check = harness.Fixture.CreateContext();
        Assert.Null(await new ExecutionQueueService(check).ClaimNextAsync("consumidor-saturacion", TimeSpan.FromMinutes(10)));
        Assert.Equal(28, await check.ExecutionQueueItems.CountAsync(x => x.Status == ExecutionQueueStatuses.Running));
        Assert.All(originalJobs, x => Assert.False(x.Token.IsCancellationRequested));
        Assert.Equal(0, harness.Dispatcher.Cancellations);
        Assert.Equal(0, harness.Dispatcher.DuplicateExecutors);
        Assert.Equal(0, harness.Dispatcher.DuplicateJobs);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ReductionDrainsRunningJobsAndRegrowthNeverDuplicatesAnExecutor()
    {
        await using var harness = await Harness.StartAsync(4, iamJobs: 20);
        await WaitAsync(() => harness.Dispatcher.Started.Count == 4);
        var original = harness.Dispatcher.Started.Values.ToDictionary(x => x.WorkerName);
        await harness.SetThreadsAsync(2);

        // Aun con un ejecutor inferior libre, tres o dos trabajos activos impiden otro claim.
        foreach (var index in new[] { 1, 2 })
        {
            var job = original.Values.Single(x => x.WorkerName.EndsWith($"-{index}", StringComparison.Ordinal));
            harness.Dispatcher.Release(job.Id);
            await harness.WaitCompletedAsync(job.Id);
            await using var check = harness.Fixture.CreateContext();
            Assert.Null(await new ExecutionQueueService(check).ClaimNextAsync("consumidor-drenaje", TimeSpan.FromMinutes(10)));
            Assert.Equal(4, harness.Dispatcher.Started.Count);
        }

        var third = original.Values.Single(x => x.WorkerName.EndsWith("-3", StringComparison.Ordinal));
        harness.Dispatcher.Release(third.Id);
        await harness.WaitCompletedAsync(third.Id);
        await WaitAsync(() => harness.Dispatcher.Started.Count == 5);
        await WaitAsync(async () => await harness.NodeStatusAsync(3) == "Standby");
        Assert.Equal(2, harness.Dispatcher.Active);

        // El índice 4 aún trabaja en su ejecución original. Subir no lo duplica.
        await harness.SetThreadsAsync(4);
        await WaitAsync(() => harness.Dispatcher.Active == 4);
        Assert.Equal(7, harness.Dispatcher.Started.Count);
        Assert.Single(harness.Dispatcher.Started.Values.Where(x => x.WorkerName.EndsWith("-4", StringComparison.Ordinal)));
        Assert.False(original.Values.Single(x => x.WorkerName.EndsWith("-4", StringComparison.Ordinal)).Token.IsCancellationRequested);
        Assert.Equal(0, harness.Dispatcher.Cancellations);
        Assert.Equal(0, harness.Dispatcher.DuplicateExecutors);
        Assert.Equal(0, harness.Dispatcher.DuplicateJobs);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task PausedCapacityCanGrowAndShrinkThenResumeWithTheConfiguredLimit()
    {
        await using var harness = await Harness.StartAsync(4, iamJobs: 3, paused: true);
        await WaitAsync(async () => await harness.NodeCountAsync("Paused") == 4);
        await harness.SetThreadsAsync(8);
        await WaitAsync(async () => await harness.NodeCountAsync("Paused") == 8);
        Assert.Empty(harness.Dispatcher.Started);
        await harness.SetThreadsAsync(1);
        await WaitAsync(async () => await harness.NodeCountAsync("Standby") == 7);
        Assert.Empty(harness.Dispatcher.Started);
        await harness.SetPausedAsync(false);
        await WaitAsync(() => harness.Dispatcher.Active == 1);
        var running = Assert.Single(harness.Dispatcher.Started.Values);
        Assert.False(running.Token.IsCancellationRequested);
        harness.Dispatcher.Release(running.Id);
        await harness.WaitCompletedAsync(running.Id);
        harness.Dispatcher.ReleaseAll();
        await WaitAsync(async () => await harness.CompletedCountAsync() == 3);
        Assert.Equal(1, harness.Dispatcher.MaximumActive);
        Assert.Equal(0, harness.Dispatcher.Cancellations);
        await harness.SetThreadsAsync(32);
        await WaitAsync(async () => await harness.NodeCountAsync("Idle") == 32);
        Assert.Equal(0, harness.Dispatcher.DuplicateExecutors);
    }

    private static Task WaitAsync(Func<bool> condition) => WaitAsync(() => Task.FromResult(condition()));

    private static async Task WaitAsync(Func<Task<bool>> condition)
    {
        var timer = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(15), "El Worker no alcanzó el estado esperado dentro de la ventana de la prueba.");
            await Task.Delay(25);
        }
    }

    // El Worker, la reserva, los scopes SQL, el heartbeat y el cierre son reales.
    // El handler se controla para mantener trabajos largos sin efectos físicos;
    // readiness y agenda se sustituyen como límites externos a este escenario.
    private sealed class ControlledDispatcher : IExecutionQueueJobDispatcher
    {
        public sealed record Job(long Id, string WorkerName, string QueueName, CancellationToken Token);
        private readonly ConcurrentDictionary<long, TaskCompletionSource<bool>> _releases = new();
        private readonly ConcurrentDictionary<string, int> _activeWorkers = new();
        private readonly ConcurrentDictionary<string, int> _activeQueues = new();
        private int _active, _maximumActive, _cancellations, _duplicateExecutors, _duplicateJobs;
        private volatile bool _releaseAll;
        public ConcurrentDictionary<long, Job> Started { get; } = new();
        public int Active => Volatile.Read(ref _active);
        public int MaximumActive => Volatile.Read(ref _maximumActive);
        public int Cancellations => Volatile.Read(ref _cancellations);
        public int DuplicateExecutors => Volatile.Read(ref _duplicateExecutors);
        public int DuplicateJobs => Volatile.Read(ref _duplicateJobs);
        public int ActiveFor(string queue) => _activeQueues.GetValueOrDefault(queue);

        public async Task<CompleteExecutionQueueItemRequest> ProcessAsync(
            ExecutionQueueItemDto item, IExecutionQueueJobRuntime runtime, CancellationToken cancellationToken)
        {
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _releases[item.Id] = release;
            if (_activeWorkers.AddOrUpdate(item.LockedByWorkerName, 1, (_, count) => count + 1) > 1)
                Interlocked.Increment(ref _duplicateExecutors);
            _activeQueues.AddOrUpdate(item.QueueName, 1, (_, count) => count + 1);
            var active = Interlocked.Increment(ref _active);
            int previous;
            do { previous = Volatile.Read(ref _maximumActive); }
            while (active > previous && Interlocked.CompareExchange(ref _maximumActive, active, previous) != previous);
            if (!Started.TryAdd(item.Id, new(item.Id, item.LockedByWorkerName, item.QueueName, cancellationToken)))
                Interlocked.Increment(ref _duplicateJobs);
            try
            {
                if (!_releaseAll) await release.Task.WaitAsync(cancellationToken);
                await runtime.EnsureCanContinueAsync(cancellationToken);
                return new(true);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Interlocked.Increment(ref _cancellations);
                throw;
            }
            finally
            {
                _activeWorkers.AddOrUpdate(item.LockedByWorkerName, 0, (_, count) => count - 1);
                _activeQueues.AddOrUpdate(item.QueueName, 0, (_, count) => count - 1);
                Interlocked.Decrement(ref _active);
            }
        }

        public void Release(long id) => _releases[id].TrySetResult(true);
        public void ReleaseAll()
        {
            _releaseAll = true;
            foreach (var release in _releases.Values) release.TrySetResult(true);
        }
    }

    private sealed class Harness : IAsyncDisposable
    {
        public PartialUpdateSqlFixture Fixture { get; } = new();
        public ControlledDispatcher Dispatcher { get; } = new();
        private ServiceProvider? _provider;
        private ExecutionQueueWorker? _worker;
        private ExecutionQueueWorker? _secondWorker;

        public async Task StartSecondRuntimeAsync()
        {
            _secondWorker = ActivatorUtilities.CreateInstance<ExecutionQueueWorker>(_provider!);
            await _secondWorker.StartAsync(CancellationToken.None);
        }

        public static async Task<Harness> StartAsync(int threads, int iamJobs, int reportJobs = 0, bool paused = false, int iamConcurrency = 8)
        {
            var harness = new Harness();
            try
            {
                await harness.Fixture.InitializeAsync();
                await using (var db = harness.Fixture.CreateContext())
                {
                    db.SystemParameters.AddRange(
                        Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                        Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                        Parameter("ExecutionQueueWorkerThreads", threads.ToString()),
                        Parameter("ExecutionQueuePollingSeconds", "1"),
                        Parameter("ExecutionQueuePaused", paused ? "true" : "false"),
                        Parameter("ExecutionQueueEnabledQueues", "iam-access,reports"),
                        Parameter("ExecutionQueue.Queue.iam-access.MaxConcurrency", iamConcurrency.ToString()),
                        Parameter("ExecutionQueue.Queue.reports.MaxConcurrency", "4"));
                    foreach (var queue in new[] { (ExecutionQueueNames.IamAccess, iamJobs), (ExecutionQueueNames.Reports, reportJobs) })
                        for (var index = 0; index < queue.Item2; index++)
                            db.ExecutionQueueItems.Add(new ExecutionQueueItem
                            {
                                QueueName = queue.Item1, JobType = "PruebaCapacidadWorker",
                                Status = ExecutionQueueStatuses.Queued, AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                                PriorityWeight = queue.Item1 == ExecutionQueueNames.IamAccess ? 10 : 70,
                                CorrelationId = Guid.NewGuid().ToString("N")
                            });
                    await db.SaveChangesAsync();
                }
                var services = new ServiceCollection();
                services.AddLogging();
                // El valor de archivo que antes imponía cuatro no limita la configuración persistida.
                services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
                    new Dictionary<string, string?> { ["SATAxis:Worker:BootstrapMaxThreads"] = "4" }).Build());
                services.AddScoped(_ => harness.Fixture.CreateContext());
                services.AddScoped<IExecutionQueueService>(provider =>
                {
                    var db = provider.GetRequiredService<SataxisDbContext>();
                    return new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
                });
                services.AddSingleton<IExecutionQueueJobDispatcher>(harness.Dispatcher);
                services.AddSingleton<IRuntimeDatabaseReadinessService, ReadyDatabase>();
                services.AddSingleton<IScheduledExecutionCoordinator, EmptyScheduler>();
                harness._provider = services.BuildServiceProvider();
                harness._worker = ActivatorUtilities.CreateInstance<ExecutionQueueWorker>(harness._provider);
                await harness._worker.StartAsync(CancellationToken.None);
                return harness;
            }
            catch { await harness.DisposeAsync(); throw; }
        }

        public async Task SetThreadsAsync(int threads)
        {
            await using var db = Fixture.CreateContext();
            var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
            var current = await queue.GetSettingsAsync();
            await queue.UpdateSettingsAsync(PutWorkerSettingsRequest.From(current with { Threads = threads }));
        }
        public async Task SetPausedAsync(bool paused)
        {
            await using var db = Fixture.CreateContext();
            var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
            if (paused) await queue.PauseGlobalAsync("Pausa de prueba aislada");
            else await queue.ResumeGlobalAsync("Reanudación de prueba aislada");
        }
        public async Task<int> NodeCountAsync(string? status = null)
        {
            await using var db = Fixture.CreateContext();
            return await db.WorkerNodes.CountAsync(x => status == null || x.Status == status);
        }
        public async Task<string?> NodeStatusAsync(int index)
        {
            await using var db = Fixture.CreateContext();
            var suffix = $"-{index}";
            return await db.WorkerNodes.Where(x => x.WorkerName.EndsWith(suffix)).Select(x => x.Status).SingleOrDefaultAsync();
        }
        public async Task<int> CompletedCountAsync()
        {
            await using var db = Fixture.CreateContext();
            return await db.ExecutionQueueItems.CountAsync(x => x.Status == ExecutionQueueStatuses.Completed);
        }
        public Task WaitCompletedAsync(long id) => WaitAsync(async () =>
        {
            await using var db = Fixture.CreateContext();
            return await db.ExecutionQueueItems.AnyAsync(x => x.Id == id && x.Status == ExecutionQueueStatuses.Completed);
        });
        public async ValueTask DisposeAsync()
        {
            Dispatcher.ReleaseAll();
            if (_secondWorker is not null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await _secondWorker.StopAsync(timeout.Token);
                _secondWorker.Dispose();
            }
            if (_worker is not null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await _worker.StopAsync(timeout.Token);
                _worker.Dispose();
            }
            if (_provider is not null) await _provider.DisposeAsync();
            await Fixture.DisposeAsync();
        }
        private static SystemParameter Parameter(string key, string value) => new()
            { Key = key, Value = value, ValueType = "String", Group = "Worker", IsEditable = true };
    }

    private sealed class ReadyDatabase : IRuntimeDatabaseReadinessService
    {
        public Task ValidateWorkerStartupAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ValidateTestDataAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private sealed class EmptyScheduler : IScheduledExecutionCoordinator
    {
        public Task<int> EnqueueDueAsync(DateTimeOffset now, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }
}
