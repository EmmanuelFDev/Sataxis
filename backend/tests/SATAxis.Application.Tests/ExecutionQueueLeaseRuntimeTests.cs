using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueLeaseRuntimeTests
{
    [Fact]
    public async Task ControlCheckReadsStateWithoutWritingAnotherHeartbeat()
    {
        var databaseName = "control-check-" + Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SataxisDbContext>(options => options
            .UseInMemoryDatabase(databaseName));
        services.AddScoped<IExecutionQueueService, ExecutionQueueService>();
        await using var provider = services.BuildServiceProvider();
        const string workerName = "TEST-SATAxisWorker-control";
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SataxisDbContext>();
            db.ExecutionQueueItems.Add(new ExecutionQueueItem
            {
                Id = 1,
                QueueName = ExecutionQueueNames.Certification,
                JobType = "CertificationCampaign.Execute",
                Status = ExecutionQueueStatuses.Running,
                LockedByWorkerName = workerName,
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10),
                CorrelationId = Guid.NewGuid().ToString("N")
            });
            await db.SaveChangesAsync();
        }

        await using var runtime = new ExecutionQueueJobRuntime(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExecutionQueueJobRuntime>.Instance,
            1, workerName, TimeSpan.FromMinutes(10), 1, 1,
            CancellationToken.None,
            heartbeatInterval: TimeSpan.FromHours(1));
        await runtime.StartAsync(CancellationToken.None);

        DateTimeOffset? before;
        await using (var scope = provider.CreateAsyncScope())
        {
            before = await scope.ServiceProvider.GetRequiredService<SataxisDbContext>()
                .ExecutionQueueItems.AsNoTracking().Where(x => x.Id == 1)
                .Select(x => x.LastHeartbeatAt).SingleAsync();
        }
        await runtime.EnsureCanContinueAsync(CancellationToken.None);
        await runtime.EnsureCanContinueAsync(CancellationToken.None);
        await using (var scope = provider.CreateAsyncScope())
        {
            var after = await scope.ServiceProvider.GetRequiredService<SataxisDbContext>()
                .ExecutionQueueItems.AsNoTracking().Where(x => x.Id == 1)
                .Select(x => x.LastHeartbeatAt).SingleAsync();
            Assert.Equal(before, after);
        }
    }

    [Fact]
    public async Task LongRunningRuntimeRenewsLeaseWithoutDependingOnProgressCallbacks()
    {
        var databaseName = "lease-runtime-" + Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<SataxisDbContext>(options => options
            .UseInMemoryDatabase(databaseName)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
        services.AddScoped<IExecutionQueueService, ExecutionQueueService>();
        await using var provider = services.BuildServiceProvider();

        const long executionQueueItemId = 1;
        const string workerName = "TEST-SATAxisWorker-1";
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SataxisDbContext>();
            db.ExecutionQueueItems.Add(new ExecutionQueueItem
            {
                Id = executionQueueItemId,
                QueueName = ExecutionQueueNames.Imports,
                JobType = "test-data.load",
                Status = ExecutionQueueStatuses.Running,
                LockedByWorkerName = workerName,
                LockedUntil = DateTimeOffset.UtcNow.AddMilliseconds(250),
                LastHeartbeatAt = DateTimeOffset.UtcNow,
                AvailableAt = DateTimeOffset.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N"),
                MaxAttempts = 2,
                Attempts = 1
            });
            await db.SaveChangesAsync();
        }

        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();
        await using (var runtime = new ExecutionQueueJobRuntime(
            scopeFactory,
            NullLogger<ExecutionQueueJobRuntime>.Instance,
            executionQueueItemId,
            workerName,
            TimeSpan.FromMilliseconds(400),
            configuredThreads: 4,
            configVersion: 1,
            stoppingToken: CancellationToken.None,
            heartbeatInterval: TimeSpan.FromMilliseconds(75)))
        {
            await runtime.StartAsync(CancellationToken.None);
            await Task.Delay(650);
            await runtime.EnsureCanContinueAsync(CancellationToken.None);
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SataxisDbContext>();
            var item = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == executionQueueItemId);
            Assert.Equal(ExecutionQueueStatuses.Running, item.Status);
            Assert.Equal(workerName, item.LockedByWorkerName);
            Assert.True(item.LastHeartbeatAt.HasValue && item.LastHeartbeatAt.Value >= DateTimeOffset.UtcNow.AddSeconds(-2));
            Assert.True(item.LockedUntil.HasValue && item.LockedUntil.Value > DateTimeOffset.UtcNow);

            var node = await db.WorkerNodes.AsNoTracking().SingleAsync(x => x.WorkerName == workerName);
            Assert.Equal("Running", node.Status);
            Assert.Equal(1, node.ActiveThreads);
        }
    }

    [Fact]
    public void TestDataLoadUsesCheckpointedCommitsInsteadOfOneMultiMinuteTransaction()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs"));

        Assert.Contains("PersistManifestCheckpointAsync", source, StringComparison.Ordinal);
        Assert.Contains("\"CoreReady\"", source, StringComparison.Ordinal);
        Assert.Contains("\"AgileReady\"", source, StringComparison.Ordinal);
        Assert.Contains("\"ScenarioReady\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("await SataxisEfTransaction.ExecuteAsync(\n            _db,\n            async ct =>\n            {\n                await SeedEnterpriseScenarioAsync", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WorkerHeartbeatUsesAnIndependentScopeAndOwnedCompletion()
    {
        var root = FindRepositoryRoot();
        var worker = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Worker", "ExecutionQueueWorker.cs"));
        var runtime = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Worker", "QueueProcessing", "ExecutionQueueJobRuntime.cs"));
        var queue = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "ExecutionQueueService.cs"));

        Assert.Contains("new ExecutionQueueJobRuntime", worker, StringComparison.Ordinal);
        Assert.Contains("CompleteOwnedByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("PeriodicTimer", runtime, StringComparison.Ordinal);
        Assert.Contains("IServiceScopeFactory", runtime, StringComparison.Ordinal);
        Assert.Contains("LeaseFailure", runtime, StringComparison.Ordinal);
        Assert.Contains("EXECUTION_QUEUE_LEASE_RENEWAL_FAILED", worker, StringComparison.Ordinal);
        Assert.Contains("último checkpoint confirmado", worker, StringComparison.Ordinal);
        Assert.Contains("Math.Clamp(item.ProgressPercent, 0, 100)", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("Math.Max(10, item.ProgressPercent)", worker, StringComparison.Ordinal);
        Assert.Contains("ExecuteUpdateAsync", queue, StringComparison.Ordinal);
        Assert.Contains("x.LockedByWorkerName == normalizedWorker", queue, StringComparison.Ordinal);
        var progressStart = runtime.IndexOf("public async Task UpdateProgressAsync", StringComparison.Ordinal);
        var controlCheckStart = runtime.IndexOf("public async Task EnsureCanContinueAsync", StringComparison.Ordinal);
        Assert.True(progressStart >= 0 && controlCheckStart > progressStart);
        var progressMethod = runtime[progressStart..controlCheckStart];
        Assert.DoesNotContain("RegisterWorkerHeartbeatAsync", progressMethod, StringComparison.Ordinal);
    }

    [Fact]
    public void ModelCompositionCommitsBeforePersonByPersonReconciliation()
    {
        var root = FindRepositoryRoot();
        var impact = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs"));
        var handler = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs"));
        var laborStart = impact.IndexOf("public async Task ApplyLaborRoleModelChangeByInternalIdAsync", StringComparison.Ordinal);
        var agileStart = impact.IndexOf("public async Task<IReadOnlyList<long>> ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync", StringComparison.Ordinal);
        var nextMethod = impact.IndexOf("public async Task ApplyPersonAgileLifecycleByInternalIdAsync", agileStart, StringComparison.Ordinal);
        var laborMethod = impact[laborStart..agileStart];
        var agileMethod = impact[agileStart..nextMethod];

        Assert.DoesNotContain("ReconcilePersonAccessByInternalIdAsync", laborMethod, StringComparison.Ordinal);
        Assert.DoesNotContain("ReconcilePersonAccessByInternalIdAsync", agileMethod, StringComparison.Ordinal);
        Assert.Contains("System.Data.IsolationLevel.Serializable", laborMethod, StringComparison.Ordinal);
        Assert.Contains("System.Data.IsolationLevel.Serializable", agileMethod, StringComparison.Ordinal);
        Assert.Contains("ApplyToPersonsAsync", handler, StringComparison.Ordinal);
        Assert.Contains("checkpoint confirmado", handler, StringComparison.Ordinal);
        Assert.Contains("procesando Identidad", handler, StringComparison.Ordinal);
        Assert.Contains("workerCheckpointToken", handler, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "installer", "internal")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se pudo localizar la raíz completa del repositorio SATAxis.");
    }
}
