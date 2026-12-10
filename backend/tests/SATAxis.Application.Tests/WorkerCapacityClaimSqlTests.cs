using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class WorkerCapacityClaimSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public Task ClaimRereadsGlobalCapacityAfterWaitingForReservation()
        => ChangedSettingBlocksClaimAsync("ExecutionQueueWorkerThreads", "2");

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public Task ClaimRereadsQueueLimitAfterWaitingForReservation()
        => ChangedSettingBlocksClaimAsync("ExecutionQueue.Queue.iam-access.MaxConcurrency", "2");

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public Task ClaimRereadsPauseAfterWaitingForReservation()
        => ChangedSettingBlocksClaimAsync("ExecutionQueuePaused", "true");

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SettingsWaitForAnOpenClaimBeforePublishingNewLimits()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var configurationDb = fixture.CreateContext();
        configurationDb.SystemParameters.AddRange(
            Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
            Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
            Parameter("ExecutionQueueWorkerThreads", "8"));
        await configurationDb.SaveChangesAsync();
        var current = await new ExecutionQueueService(configurationDb).GetSettingsAsync();
        await using var connection = new SqlConnection(configurationDb.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource=N'SATAxis.ExecutionQueue.Claim', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000; SELECT @result;";
            Assert.True(Convert.ToInt32(await command.ExecuteScalarAsync()) >= 0);
        }
        var boundary = new ClaimBoundaryInterceptor();
        await using var writer = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(boundary).Options);
        var update = new ExecutionQueueService(writer, audit: PartialUpdateSqlFixture.Audit(writer))
            .UpdateSettingsAsync(PutWorkerSettingsRequest.From(current with { Threads = 2 }));
        try
        {
            await boundary.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(update.IsCompleted);
            Assert.Equal("8", await configurationDb.SystemParameters.AsNoTracking()
                .Where(x => x.Key == "ExecutionQueueWorkerThreads").Select(x => x.Value).SingleAsync());
        }
        finally { await transaction.CommitAsync(); }
        var saved = await update;
        Assert.Equal(2, saved.Threads);
        Assert.Equal(current.ConfigVersion + 1, saved.ConfigVersion);
        await using var check = fixture.CreateContext();
        Assert.Equal(2, (await new ExecutionQueueService(check).GetSettingsAsync()).Threads);
        Assert.Single(await check.AuditLogs.ToArrayAsync());
    }

    private static async Task ChangedSettingBlocksClaimAsync(string key, string value)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long pendingId;
        await using (var seed = fixture.CreateContext())
        {
            seed.SystemParameters.AddRange(
                Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                Parameter("ExecutionQueueWorkerThreads", "8"),
                Parameter("ExecutionQueueEnabledQueues", "iam-access"),
                Parameter("ExecutionQueuePaused", "false"),
                Parameter("ExecutionQueue.Queue.iam-access.MaxConcurrency", "8"));
            var now = DateTimeOffset.UtcNow;
            for (var index = 1; index <= 2; index++)
                seed.ExecutionQueueItems.Add(new ExecutionQueueItem
                {
                    QueueName = ExecutionQueueNames.IamAccess, JobType = "PruebaReservaCapacidad",
                    Status = ExecutionQueueStatuses.Running, Attempts = 1, StartedAt = now,
                    LastHeartbeatAt = now, LastProgressAt = now, LockedUntil = now.AddMinutes(10),
                    LockedByWorkerName = $"ejecutor-activo-{index}", CorrelationId = Guid.NewGuid().ToString("N")
                });
            var pending = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.IamAccess, JobType = "PruebaReservaCapacidad",
                Status = ExecutionQueueStatuses.Queued, AvailableAt = now.AddMinutes(-1),
                CorrelationId = Guid.NewGuid().ToString("N")
            };
            seed.ExecutionQueueItems.Add(pending);
            await seed.SaveChangesAsync();
            pendingId = pending.Id;
        }

        await using var configurationDb = fixture.CreateContext();
        await using var connection = new SqlConnection(configurationDb.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource=N'SATAxis.ExecutionQueue.Claim', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000; SELECT @result;";
            Assert.True(Convert.ToInt32(await command.ExecuteScalarAsync()) >= 0);
        }
        var boundary = new ClaimBoundaryInterceptor();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(boundary).Options);
        var claim = new ExecutionQueueService(db).ClaimNextAsync("consumidor-esperando", TimeSpan.FromMinutes(10));
        try
        {
            // Se leyó la configuración anterior y el claim aún espera una conexión real.
            await boundary.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using var writer = fixture.CreateContext();
            (await writer.SystemParameters.SingleAsync(x => x.Key == key)).Value = value;
            await writer.SaveChangesAsync();
        }
        finally
        {
            await transaction.CommitAsync();
        }
        Assert.Null(await claim);
        await using var verify = fixture.CreateContext();
        var queued = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == pendingId);
        Assert.Equal(ExecutionQueueStatuses.Queued, queued.Status);
        Assert.Equal(0, queued.Attempts);
        var running = await verify.ExecutionQueueItems.Where(x => x.Status == ExecutionQueueStatuses.Running).ToArrayAsync();
        Assert.Equal(2, running.Length);
        Assert.All(running, x => { Assert.False(x.CancelRequested); Assert.Equal(1, x.Attempts); });
    }

    private static SystemParameter Parameter(string key, string value) => new()
        { Key = key, Value = value, ValueType = "String", Group = "Worker", IsEditable = true };

    private sealed class ClaimBoundaryInterceptor : DbCommandInterceptor
    {
        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SATAxis.ExecutionQueue.Claim", StringComparison.Ordinal))
                Entered.TrySetResult(true);
            return ValueTask.FromResult(result);
        }
    }
}
