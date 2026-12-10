using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueRecoveryConcurrencySqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task RecoveryRowVersionRaceAbortsClaimAndRetriesWithoutWorkerError()
    {
        const string prefix = "SATAxisQueueRecoveryRaceTest_";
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
        var competitor = new RecoveryRaceInterceptor(connectionString);
        var options = CreateOptions(connectionString, competitor);
        var cleanOptions = CreateOptions(connectionString);
        long itemId = 0;

        try
        {
            await using (var db = new SataxisDbContext(options))
            {
                await db.Database.MigrateAsync();
                db.SystemParameters.AddRange(
                    Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                    Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                    Parameter("ExecutionQueueEnabledQueues", "iam-access"),
                    Parameter("ExecutionQueuePaused", "false"),
                    Parameter("ExecutionQueueWorkerThreads", "1"),
                    Parameter("ExecutionQueuePollingSeconds", "1"),
                    Parameter("ExecutionQueueLockMinutes", "10"));
                var expired = new ExecutionQueueItem
                {
                    QueueName = ExecutionQueueNames.IamAccess,
                    JobType = "recovery-concurrency-sql-test",
                    Status = ExecutionQueueStatuses.Running,
                    Attempts = 1,
                    MaxAttempts = 3,
                    AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-20),
                    LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-10),
                    LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-10),
                    LastProgressAt = DateTimeOffset.UtcNow.AddMinutes(-10),
                    LockedByWorkerName = "worker-expired",
                    CorrelationId = Guid.NewGuid().ToString("N")
                };
                db.ExecutionQueueItems.Add(expired);
                await db.SaveChangesAsync();
                itemId = expired.Id;
                competitor.Arm(itemId);

                var claim = await new ExecutionQueueService(db)
                    .ClaimNextAsync("worker-recovery", TimeSpan.FromMinutes(10));

                Assert.Null(claim);
                Assert.Equal(1, competitor.UpdatesInjected);
            }

            await using (var verification = new SataxisDbContext(cleanOptions))
            {
                var afterConflict = await verification.ExecutionQueueItems.IgnoreQueryFilters()
                    .SingleAsync(x => x.Id == itemId);
                Assert.Equal(ExecutionQueueStatuses.Running, afterConflict.Status);
                Assert.Equal(RecoveryRaceInterceptor.CompetingMessage, afterConflict.ProgressMessage);
            }

            await using (var retry = new SataxisDbContext(cleanOptions))
            {
                var claim = await new ExecutionQueueService(retry)
                    .ClaimNextAsync("worker-recovery", TimeSpan.FromMinutes(10));

                Assert.Null(claim);
            }

            await using (var verification = new SataxisDbContext(cleanOptions))
            {
                var recovered = await verification.ExecutionQueueItems.IgnoreQueryFilters()
                    .SingleAsync(x => x.Id == itemId);
                Assert.Equal(ExecutionQueueStatuses.Retry, recovered.Status);
                Assert.Null(recovered.LockedUntil);
                Assert.Equal(string.Empty, recovered.LockedByWorkerName);
                Assert.Equal(1, await verification.ExecutionQueueItemLogs
                    .IgnoreQueryFilters()
                    .CountAsync(x => x.ExecutionQueueItemId == itemId));
            }
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            }

            await using var cleanup = new SataxisDbContext(cleanOptions);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static DbContextOptions<SataxisDbContext> CreateOptions(
        string connectionString,
        params IInterceptor[] interceptors
    )
    {
        var builder = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema));
        if (interceptors.Length > 0)
        {
            builder.AddInterceptors(interceptors);
        }
        return builder.Options;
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

    private sealed class RecoveryRaceInterceptor(string connectionString) : DbCommandInterceptor
    {
        public const string CompetingMessage = "Actualización concurrente confirmada";
        private long _itemId;
        private int _armed;

        public int UpdatesInjected { get; private set; }

        public void Arm(long itemId)
        {
            _itemId = itemId;
            _armed = 1;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("UPDATE [sataxis].[ExecutionQueueItem]", StringComparison.Ordinal)
                && Interlocked.Exchange(ref _armed, 0) == 1)
            {
                await using var connection = new SqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);
                await using var competingCommand = connection.CreateCommand();
                competingCommand.CommandText = """
                    UPDATE [sataxis].[ExecutionQueueItem]
                    SET [ProgressMessage] = @message, [UpdatedAt] = SYSUTCDATETIME()
                    WHERE [Id] = @id;
                    """;
                competingCommand.Parameters.AddWithValue("@message", CompetingMessage);
                competingCommand.Parameters.AddWithValue("@id", _itemId);
                Assert.Equal(1, await competingCommand.ExecuteNonQueryAsync(cancellationToken));
                UpdatesInjected++;
            }

            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
