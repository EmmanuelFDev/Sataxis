using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SataxisEfTransactionIsolationSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task SerializableTransactionRestoresReadCommittedOnTheSameConnection()
    {
        const string prefix = "SATAxisIsolationTest_";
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
            // El instalador habilita Snapshot fuera de la migración. Esta base temporal
            // debe reproducir ese prerrequisito para la lectura consistente de logs.
            await db.Database.ExecuteSqlRawAsync("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;");
            await db.Database.OpenConnectionAsync();
            try
            {
                Assert.Equal(2, await IsolationLevelAsync(db));
                await SataxisEfTransaction.ExecuteAsync(db, _ => Task.CompletedTask,
                    isolationLevel: IsolationLevel.Serializable);
                Assert.Equal(2, await IsolationLevelAsync(db));
                var queue = new ExecutionQueueService(db);
                await queue.MetricsAsync();
                await queue.LogsByInternalIdAsync(new PagedRequest(1, 20, null));
                Assert.Equal(2, await IsolationLevelAsync(db));
                await queue.GetSettingsAsync();
                Assert.Equal(2, await IsolationLevelAsync(db));

                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    SataxisEfTransaction.ExecuteAsync(db, _ => throw new InvalidOperationException("Rollback de prueba"),
                        isolationLevel: IsolationLevel.Serializable));
                Assert.Equal(2, await IsolationLevelAsync(db));
                await queue.MetricsAsync();
                Assert.Equal(2, await IsolationLevelAsync(db));
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static async Task<int> IsolationLevelAsync(SataxisDbContext db)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT transaction_isolation_level FROM sys.dm_exec_sessions WHERE session_id = @@SPID";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
