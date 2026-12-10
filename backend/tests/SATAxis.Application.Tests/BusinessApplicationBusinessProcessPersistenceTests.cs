using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System.Text.Json;
using System.Text.RegularExpressions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class BusinessApplicationBusinessProcessPersistenceTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task SaveReconcilesDirectBusinessProcessLinksAndReturnsPublicIds()
    {
        var server = Environment.GetEnvironmentVariable("SATAXIS_LIVE_SQL_SERVER") ?? "localhost";
        var databaseName = "SATAxisBusinessProcessTest_" + Guid.NewGuid().ToString("N");
        var masterConnectionString = BuildConnectionString(server, "master");
        EnsureSafeDatabaseName(databaseName);
        try
        {
            await CreateDatabaseAsync(masterConnectionString, databaseName);
            await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(BuildConnectionString(server, databaseName), sql => sql.EnableRetryOnFailure())
                .Options);
            await db.Database.MigrateAsync();
            await ApplicationModelSqlTestPolicies.UseImmediateAsync(db);
            var platform = new TechnicalPlatform { Code = "WEB", Name = "Web", Status = "Active" };
            var first = new BusinessProcess { Code = "VENTAS", Name = "Ventas", Status = "Active" };
            var second = new BusinessProcess { Code = "COBROS", Name = "Cobros", Status = "Active" };
            db.AddRange(platform, first, second);
            await db.SaveChangesAsync();
            var service = new BusinessApplicationManagementService(db, new NullAuditWriter());

            var created = await service.CreateAsync(new SaveBusinessApplicationRequest(
                "CRM", "CRM", "", "Medium", null, null, "Active", "OnDemand", [first.PublicId]));
            var updated = await service.UpdateAsync(created.PublicId, new PutBusinessApplicationRequest
            {
                Code = "CRM", Name = "CRM", Description = "",
                Criticality = "Medium", Status = "Active", CertificationFrequency = "OnDemand",
                BusinessProcessIds = [second.PublicId], RowVersion = created.RowVersion
            });

            Assert.NotNull(updated);
            Assert.Equal(new[] { second.PublicId }, updated!.BusinessProcessPublicIds);
            var json = JsonSerializer.Serialize(updated, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Contains("\"technicalPlatformIds\"", json, StringComparison.Ordinal);
            Assert.Contains("\"businessProcessIds\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("technicalPlatformLinks", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("businessProcessLinks", json, StringComparison.OrdinalIgnoreCase);
            db.ChangeTracker.Clear();
            var links = await db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters()
                .Where(link => link.BusinessApplicationId == created.Id)
                .ToListAsync();
            Assert.Collection(
                links.OrderBy(link => link.BusinessProcessId),
                removedLink =>
                {
                    Assert.Equal(first.Id, removedLink.BusinessProcessId);
                    Assert.True(removedLink.IsDeleted);
                },
                activeLink =>
                {
                    Assert.Equal(second.Id, activeLink.BusinessProcessId);
                    Assert.False(activeLink.IsDeleted);
                });
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await DropDatabaseAsync(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task SaveDoesNotAddAnInactiveBusinessProcessButKeepsAnExistingOne()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "WEB", Name = "Web", Status = "Active" };
        var process = new BusinessProcess { Code = "LEG", Name = "Legado", Status = "Inactive" };
        db.AddRange(platform, process);
        await db.SaveChangesAsync();
        var service = new BusinessApplicationManagementService(db, new NullAuditWriter());
        var request = new SaveBusinessApplicationRequest(
            "LEGACY",
            "Legacy",
            "",
            "Medium",
            null,
            null,
            "Active",
            "OnDemand",
            [process.PublicId]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(request));
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"business-application-process-{Guid.NewGuid():N}")
            // Este caso acredita validación de negocio; las transacciones se verifican en SQL aislado.
            .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private static string BuildConnectionString(string server, string databaseName)
    {
        return new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            TrustServerCertificate = true,
            ConnectTimeout = 10
        }.ConnectionString;
    }

    private static async Task CreateDatabaseAsync(string masterConnectionString, string databaseName)
    {
        EnsureSafeDatabaseName(databaseName);
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{databaseName}]";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropDatabaseAsync(string masterConnectionString, string databaseName)
    {
        EnsureSafeDatabaseName(databaseName);
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID(N'{databaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{databaseName}];
            END
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static void EnsureSafeDatabaseName(string databaseName)
    {
        if (!Regex.IsMatch(databaseName, "^SATAxisBusinessProcessTest_[0-9a-f]{32}$", RegexOptions.CultureInvariant))
        {
            throw new InvalidOperationException("El nombre de la base temporal no es seguro.");
        }
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null)
        {
            return Task.CompletedTask;
        }
    }
}
