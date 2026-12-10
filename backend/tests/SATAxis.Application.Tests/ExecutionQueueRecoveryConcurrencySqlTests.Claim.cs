using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueRecoveryConcurrencySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReadyClaimRowVersionRaceRollsBackItsAttemptAndLogBeforeRereading()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long id;
        await using (var setup = fixture.CreateContext())
        {
            setup.AddRange(Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                Parameter("ExecutionQueueEnabledQueues", "iam-access"), Parameter("ExecutionQueuePaused", "false"));
            var job = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess,
                JobType = "Reclamo concurrente de prueba", Status = ExecutionQueueStatuses.Queued,
                MaxAttempts = 3, AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1) };
            setup.Add(job); await setup.SaveChangesAsync(); id = job.Id;
        }
        await using var connectionContext = fixture.CreateContext();
        var race = new RecoveryRaceInterceptor(connectionContext.Database.GetConnectionString()!);
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(race).Options;
        race.Arm(id);
        await using (var contender = new SataxisDbContext(options))
            Assert.Null(await new ExecutionQueueService(contender).ClaimNextAsync("competidor", TimeSpan.FromMinutes(5)));
        Assert.Equal(1, race.UpdatesInjected);
        await using (var verify = fixture.CreateContext())
        {
            var row = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == id);
            Assert.Equal(ExecutionQueueStatuses.Queued, row.Status); Assert.Equal(0, row.Attempts);
            Assert.Equal(RecoveryRaceInterceptor.CompetingMessage, row.ProgressMessage);
            Assert.Empty(await verify.ExecutionQueueItemLogs.Where(x => x.ExecutionQueueItemId == id).ToArrayAsync());
        }
        await using (var next = fixture.CreateContext())
        {
            var row = await new ExecutionQueueService(next).ClaimNextAsync("nuevo", TimeSpan.FromMinutes(5));
            Assert.Equal(id, row?.Id); Assert.Equal(1, row?.Attempts); Assert.Equal(3, row?.MaxAttempts);
            Assert.Single(await next.ExecutionQueueItemLogs.Where(x => x.ExecutionQueueItemId == id).ToArrayAsync());
        }
    }
}
