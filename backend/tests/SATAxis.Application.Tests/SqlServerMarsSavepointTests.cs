using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class SqlServerMarsSavepointTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task SaveChangesInsideExplicitTransactionCreatesSavepointWhenMarsIsDisabled()
    {
        const string prefix = "SATAxisMarsSavepointTest_";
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
        var savepointObserver = new SavepointObserver();
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .AddInterceptors(savepointObserver)
            .Options;

        try
        {
            await using var db = new SataxisDbContext(options);
            await db.Database.MigrateAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.SystemParameters.Add(new SystemParameter
            {
                Key = "SqlServerMarsSavepointContract",
                Value = "created",
                ValueType = "String",
                Group = "Pruebas",
                Description = "Verifica la creación de savepoints sin MARS."
            });

            await db.SaveChangesAsync();

            Assert.Equal(1, savepointObserver.CreatedSavepointCount);
            await transaction.RollbackAsync();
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

    private sealed class SavepointObserver : DbTransactionInterceptor
    {
        public int CreatedSavepointCount { get; private set; }

        public override Task CreatedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            CreatedSavepointCount++;
            return Task.CompletedTask;
        }
    }
}
