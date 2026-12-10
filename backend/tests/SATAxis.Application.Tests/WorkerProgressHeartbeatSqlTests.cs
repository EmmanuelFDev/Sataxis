using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class WorkerProgressHeartbeatSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ProgressRetriesOnlyItsInternalSaveAfterConcurrentLeaseHeartbeat()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        const string workerName = "worker-progress-race";
        long queueItemId;
        await using (var seed = fixture.CreateContext())
        {
            var item = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.Certification,
                JobType = "CertificationCampaign.Execute",
                Status = ExecutionQueueStatuses.Running,
                LockedByWorkerName = workerName,
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10),
                CorrelationId = Guid.NewGuid().ToString("N")
            };
            seed.ExecutionQueueItems.Add(item);
            await seed.SaveChangesAsync();
            queueItemId = item.Id;
        }

        var race = new LeaseHeartbeatBeforeProgressSave(fixture, queueItemId, workerName);
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(race).Options;
        await using (var writer = new SataxisDbContext(options))
        {
            var result = await new ExecutionQueueService(writer).UpdateOwnedProgressByInternalIdAsync(
                queueItemId, workerName, TimeSpan.FromMinutes(10),
                new UpdateExecutionQueueProgressRequest(42, 2, 5, "Procesando", "checkpoint-1"));
            Assert.NotNull(result);
        }

        Assert.Equal(1, race.Injections);
        await using var verify = fixture.CreateContext();
        var stored = await verify.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == queueItemId);
        Assert.Equal(ExecutionQueueStatuses.Running, stored.Status);
        Assert.Equal(42, stored.ProgressPercent);
        Assert.Equal(2, stored.ProgressCurrent);
        Assert.Equal(5, stored.ProgressTotal);
        Assert.Contains("checkpoint-1", stored.ResultJson, StringComparison.Ordinal);
        Assert.Equal(workerName, stored.LockedByWorkerName);
    }

    private sealed class LeaseHeartbeatBeforeProgressSave(
        PartialUpdateSqlFixture fixture, long queueItemId, string workerName) : SaveChangesInterceptor
    {
        private int _injections;
        public int Injections => _injections;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<ExecutionQueueItem>()
                    .Any(entry => entry.State == EntityState.Modified) == true
                && Interlocked.CompareExchange(ref _injections, 1, 0) == 0)
            {
                await using var competitor = fixture.CreateContext();
                await new ExecutionQueueService(competitor).HeartbeatByInternalIdAsync(
                    queueItemId, workerName, TimeSpan.FromMinutes(10), cancellationToken);
            }
            return result;
        }
    }
}
