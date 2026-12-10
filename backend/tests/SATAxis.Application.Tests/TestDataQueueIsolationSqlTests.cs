using System.Collections.Concurrent;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TestDataQueueIsolationSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task TestDataLoadClaimsAnExclusiveWorkerWindowOnSqlServer()
    {
        const string prefix = "SATAxisQueueIsolationTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new SqlConnectionStringBuilder
        {
            DataSource = Environment.GetEnvironmentVariable("SATAXIS_LIVE_SQL_SERVER") ?? "localhost",
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            ConnectTimeout = 10,
            MultipleActiveResultSets = false
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;

        try
        {
            await using var db = new SataxisDbContext(options);
            await db.Database.MigrateAsync();
            db.SystemParameters.AddRange(
                Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                Parameter("ExecutionQueueEnabledQueues", "imports,iam-access"),
                Parameter("ExecutionQueuePaused", "false"),
                Parameter("ExecutionQueueWorkerThreads", "4"),
                Parameter("ExecutionQueuePollingSeconds", "1"),
                Parameter("ExecutionQueueLockMinutes", "10"),
                Parameter("ExecutionQueue.Queue.imports.MaxConcurrency", "1"),
                Parameter("ExecutionQueue.Queue.iam-access.MaxConcurrency", "4"));
            var backgroundWork = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.IamAccess,
                JobType = "test-background-work",
                Status = ExecutionQueueStatuses.Queued,
                PriorityWeight = 1,
                AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                CorrelationId = Guid.NewGuid().ToString("N"),
                MaxAttempts = 1
            };
            var testDataLoad = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.Imports,
                JobType = TestDataQueueJobTypes.Load,
                Status = ExecutionQueueStatuses.Queued,
                PriorityWeight = 25,
                AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                CorrelationId = Guid.NewGuid().ToString("N"),
                MaxAttempts = 2
            };
            db.ExecutionQueueItems.AddRange(backgroundWork, testDataLoad);
            await db.SaveChangesAsync();

            var service = new ExecutionQueueService(db);
            var loadClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-1", TimeSpan.FromMinutes(10));

            Assert.NotNull(loadClaim);
            Assert.Equal(testDataLoad.PublicId, loadClaim!.PublicId);
            Assert.Null(await service.ClaimNextAsync("TEST-SATAxisWorker-2", TimeSpan.FromMinutes(10)));

            var trackedLoad = await db.ExecutionQueueItems.SingleAsync(x => x.Id == testDataLoad.Id);
            trackedLoad.Status = ExecutionQueueStatuses.Completed;
            trackedLoad.FinishedAt = DateTimeOffset.UtcNow;
            trackedLoad.LockedUntil = null;
            trackedLoad.LockedByWorkerName = string.Empty;
            await db.SaveChangesAsync();

            var backgroundClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-2", TimeSpan.FromMinutes(10));
            Assert.NotNull(backgroundClaim);
            Assert.Equal(backgroundWork.PublicId, backgroundClaim!.PublicId);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            }
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task EmptyClaimProbeStillFindsNewWorkAndRecoversExpiredRunningLease()
    {
        const string prefix = "SATAxisQueueProbeTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new SqlConnectionStringBuilder
        {
            DataSource = Environment.GetEnvironmentVariable("SATAXIS_LIVE_SQL_SERVER") ?? "localhost",
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            ConnectTimeout = 10,
            MultipleActiveResultSets = false
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;

        try
        {
            await using var db = new SataxisDbContext(options);
            await db.Database.MigrateAsync();
            db.SystemParameters.AddRange(
                Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                Parameter("ExecutionQueueEnabledQueues", "iam-access"),
                Parameter("ExecutionQueuePaused", "false"));
            await db.SaveChangesAsync();

            var service = new ExecutionQueueService(db);
            Assert.Null(await service.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)));

            var item = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.IamAccess,
                JobType = "test-probe-work",
                Status = ExecutionQueueStatuses.Queued,
                PriorityWeight = 1,
                AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                CorrelationId = Guid.NewGuid().ToString("N"),
                MaxAttempts = 2
            };
            db.ExecutionQueueItems.Add(item);
            await db.SaveChangesAsync();

            var claimed = await service.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10));
            Assert.NotNull(claimed);
            Assert.Equal(item.PublicId, claimed!.PublicId);

            item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-10);
            item.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-10);
            item.LastProgressAt = DateTimeOffset.UtcNow.AddMinutes(-10);
            item.StartedAt = DateTimeOffset.UtcNow.AddMinutes(-10);
            await db.SaveChangesAsync();

            Assert.Null(await service.ClaimNextAsync("worker-otro", TimeSpan.FromMinutes(10)));
            await using var read = new SataxisDbContext(options);
            var recovered = await read.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == item.Id);
            Assert.Equal(ExecutionQueueStatuses.Retry, recovered.Status);
            Assert.Null(recovered.LockedUntil);
            Assert.Equal(string.Empty, recovered.LockedByWorkerName);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            }
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task PersonReconciliationClaimsShareOneEffectiveAccessWriterOnSqlServer()
    {
        const string prefix = "SATAxisQueueWriterTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new SqlConnectionStringBuilder
        {
            DataSource = Environment.GetEnvironmentVariable("SATAXIS_LIVE_SQL_SERVER") ?? "localhost",
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            ConnectTimeout = 10,
            MultipleActiveResultSets = false
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;

        try
        {
            await using var db = new SataxisDbContext(options);
            await db.Database.MigrateAsync();
            db.SystemParameters.AddRange(
                Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                Parameter("ExecutionQueueEnabledQueues", "iam-access"),
                Parameter("ExecutionQueuePaused", "false"),
                Parameter("ExecutionQueueWorkerThreads", "4"),
                Parameter("ExecutionQueuePollingSeconds", "1"),
                Parameter("ExecutionQueueLockMinutes", "10"),
                Parameter("ExecutionQueue.Queue.iam-access.MaxConcurrency", "4"));
            await db.SaveChangesAsync();
            var service = new ExecutionQueueService(db);
            var first = await AddPersonReconciliationAsync(service, 5101);
            var second = await AddPersonReconciliationAsync(service, 5102);

            var firstClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-1", TimeSpan.FromMinutes(10));
            var blockedClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-2", TimeSpan.FromMinutes(10));

            Assert.NotNull(firstClaim);
            Assert.Equal(first.PublicId, firstClaim!.PublicId);
            Assert.Null(blockedClaim);
            var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
            Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
            Assert.Contains("access-model-person-reconciliation:writer", waiting.ResourceKeysJson, StringComparison.Ordinal);

            await service.CompleteOwnedByInternalIdAsync(
                first.Id,
                "TEST-SATAxisWorker-1",
                new CompleteExecutionQueueItemRequest(true));
            var secondClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-2", TimeSpan.FromMinutes(10));

            Assert.NotNull(secondClaim);
            Assert.Equal(second.PublicId, secondClaim!.PublicId);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            }
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task ConcurrentMonitorReadsDoNotBlockOrDuplicateWorkerClaimsOnSqlServer()
    {
        const string prefix = "SATAxisQueueObservationTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new SqlConnectionStringBuilder
        {
            DataSource = Environment.GetEnvironmentVariable("SATAXIS_LIVE_SQL_SERVER") ?? "localhost",
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            ConnectTimeout = 10,
            MultipleActiveResultSets = false
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;

        try
        {
            await using (var setup = new SataxisDbContext(options))
            {
                await setup.Database.MigrateAsync();
            }

            // La instalación observada usa RCSI. Activarlo sólo en esta base temporal
            // reproduce las lecturas READ COMMITTED sin cambiar SATAxis instalada.
            var masterString = new SqlConnectionStringBuilder(connectionString)
            {
                InitialCatalog = "master"
            }.ConnectionString;
            await using (var master = new SqlConnection(masterString))
            {
                await master.OpenAsync();
                await using var command = master.CreateCommand();
                command.CommandText = $"ALTER DATABASE [{databaseName}] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE";
                await command.ExecuteNonQueryAsync();
            }

            const int jobCount = 96;
            await using (var setup = new SataxisDbContext(options))
            {
                setup.SystemParameters.AddRange(
                    Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                    Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                    Parameter("ExecutionQueueEnabledQueues", "iam-access"),
                    Parameter("ExecutionQueuePaused", "false"),
                    Parameter("ExecutionQueueWorkerThreads", "8"),
                    Parameter("ExecutionQueuePollingSeconds", "1"),
                    Parameter("ExecutionQueueLockMinutes", "10"),
                    Parameter("ExecutionQueue.Queue.iam-access.MaxConcurrency", "8"));
                setup.ExecutionQueueItems.AddRange(Enumerable.Range(0, jobCount).Select(_ => new ExecutionQueueItem
                {
                    QueueName = ExecutionQueueNames.IamAccess,
                    JobType = "test-background-work",
                    Status = ExecutionQueueStatuses.Queued,
                    PriorityWeight = 1,
                    AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                    CorrelationId = Guid.NewGuid().ToString("N"),
                    MaxAttempts = 1
                }));
                await setup.SaveChangesAsync();
            }

            var claimed = new ConcurrentDictionary<Guid, string>();
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task ObserveAsync()
            {
                await start.Task;
                await using var db = new SataxisDbContext(options);
                await db.Database.OpenConnectionAsync();
                try
                {
                    async Task AssertReadCommittedAsync()
                    {
                        await using var isolation = db.Database.GetDbConnection().CreateCommand();
                        isolation.CommandText = "SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID";
                        Assert.Equal(2, Convert.ToInt32(await isolation.ExecuteScalarAsync()));
                    }

                    await SataxisEfTransaction.ExecuteAsync(db, _ => Task.CompletedTask,
                        isolationLevel: IsolationLevel.Serializable);
                    await AssertReadCommittedAsync();
                    await Assert.ThrowsAsync<InvalidOperationException>(() =>
                        SataxisEfTransaction.ExecuteAsync(db,
                            _ => Task.FromException(new InvalidOperationException("Rollback de prueba")),
                            isolationLevel: IsolationLevel.Serializable));
                    await AssertReadCommittedAsync();
                    for (var cycle = 0; cycle < 32; cycle++)
                    {
                        var queue = new ExecutionQueueService(db);
                        await queue.MetricsAsync();
                        await queue.LogsByInternalIdAsync(new PagedRequest(1, 20, null));
                        await queue.GetSettingsAsync();
                        await AssertReadCommittedAsync();
                    }
                }
                finally
                {
                    await db.Database.CloseConnectionAsync();
                }
            }

            async Task WorkAsync(string workerName)
            {
                await start.Task;
                for (var cycle = 0; cycle < 400 && claimed.Count < jobCount; cycle++)
                {
                    ExecutionQueueItemDto? item;
                    await using (var claimDb = new SataxisDbContext(options))
                    {
                        item = await new ExecutionQueueService(claimDb)
                            .ClaimNextAsync(workerName, TimeSpan.FromMinutes(10));
                    }
                    if (item is null)
                    {
                        await Task.Delay(10);
                        continue;
                    }

                    Assert.True(claimed.TryAdd(item.PublicId, workerName),
                        $"El trabajo {item.PublicId} fue reclamado más de una vez.");
                    await using (var heartbeatDb = new SataxisDbContext(options))
                    {
                        await new ExecutionQueueService(heartbeatDb)
                            .HeartbeatByInternalIdAsync(item.Id, workerName, TimeSpan.FromMinutes(10));
                    }
                    await using (var completionDb = new SataxisDbContext(options))
                    {
                        await new ExecutionQueueService(completionDb)
                            .CompleteOwnedByInternalIdAsync(item.Id, workerName,
                                new CompleteExecutionQueueItemRequest(true));
                    }
                }
            }

            var operations = new[]
            {
                ObserveAsync(), ObserveAsync(), ObserveAsync(), ObserveAsync(),
                ObserveAsync(), ObserveAsync(), ObserveAsync(), ObserveAsync(),
                WorkAsync("TEST-SATAxisWorker-1"), WorkAsync("TEST-SATAxisWorker-2"),
                WorkAsync("TEST-SATAxisWorker-3"), WorkAsync("TEST-SATAxisWorker-4"),
                WorkAsync("TEST-SATAxisWorker-5"), WorkAsync("TEST-SATAxisWorker-6"),
                WorkAsync("TEST-SATAxisWorker-7"), WorkAsync("TEST-SATAxisWorker-8")
            };
            start.SetResult();
            await Task.WhenAll(operations);

            await using var verify = new SataxisDbContext(options);
            Assert.Equal(jobCount, claimed.Count);
            var jobs = await verify.ExecutionQueueItems.AsNoTracking().ToListAsync();
            Assert.Equal(jobCount, jobs.Count);
            Assert.All(jobs, item =>
            {
                Assert.Equal(ExecutionQueueStatuses.Completed, item.Status);
                Assert.Equal(1, item.Attempts);
            });
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            }
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static Task<ExecutionQueueItemDto> AddPersonReconciliationAsync(
        IExecutionQueueService service,
        long personId
    )
    {
        return service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.AccessModelPersonReconciliation,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: $"{{\"personId\":{personId}}}",
            Priority: "Normal",
            PriorityWeight: 50,
            RequestSource: "Prueba SQL de serialización de escritura",
            EntityType: nameof(Person),
            InternalEntityId: personId,
            Resources:
            [
                new EnqueueExecutionResourceRequest(
                    $"person-access:{personId:D20}",
                    "el acceso efectivo de la Persona")
            ]));
    }

    private static SystemParameter Parameter(string key, string value)
    {
        return new SystemParameter
        {
            Key = key,
            Value = value,
            ValueType = "String",
            Group = "Worker",
            IsEditable = true,
            Description = key
        };
    }
}
