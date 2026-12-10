using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task CompleteTestSetsSwitchInTheSameDatabaseWithoutMixingOrLosingHistorySql()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(
            $"Server=localhost;Database={databaseName};Integrated Security=True;Encrypt=False",
            sql => sql.CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options, includeDemo: true);
            var history = new AuditLog
            {
                Action = "UnrelatedSetSwitchHistory",
                Message = "Historia ajena al intercambio de sets",
                CorrelationId = Guid.NewGuid().ToString("D")
            };
            fixture.Db.AuditLogs.Add(history);
            await fixture.Db.SaveChangesAsync();
            var historyId = history.Id;
            var historyVersion = history.RowVersion.ToArray();

            await fixture.TestData.LoadAsync("Cargar default en SQL aislado", setIdentifier: "default");
            fixture.Db.ChangeTracker.Clear();
            await AssertManualPermissionRecipientMappingsAsync(fixture, "_pr1");
            await AssertSatcsMinimumAsync();
            await AssertAgileCatalogAndRecipientsAsync(fixture.Db, "_PR1");
            var recipientCount = await fixture.Db.ApplicationConnectorAccountRecipients.CountAsync();
            async Task AssertSatcsMinimumAsync()
            {
                var connector = await fixture.Db.Connectors.AsNoTracking().SingleAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE");
                using var configuration = System.Text.Json.JsonDocument.Parse(connector.OperationalConfigurationJson);
                var mechanism = Assert.Single(configuration.RootElement.GetProperty("mechanisms").EnumerateArray());
                Assert.Equal("5", mechanism.GetProperty("minimumAccessReference").GetString());
            }
            var defaultAccountIds = await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync();
            await Assert.ThrowsAsync<TestDataSetConflictException>(() =>
                fixture.TestData.LoadAsync("No mezclar Demo con default", setIdentifier: "Demo"));
            Assert.Equal(defaultAccountIds, await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync());

            await fixture.TestData.RemoveAsync("Retirar default antes del intercambio", setIdentifier: "default");
            fixture.Db.ChangeTracker.Clear();
            Assert.Empty(await fixture.Db.Accounts.IgnoreQueryFilters().ToArrayAsync());
            await fixture.TestData.LoadAsync("Cargar Demo en la misma base", setIdentifier: "Demo");
            fixture.Db.ChangeTracker.Clear();
            await AssertManualPermissionRecipientMappingsAsync(fixture, "");
            await AssertSatcsMinimumAsync();
            var demoAccountIds = await fixture.Db.Accounts.Select(x => x.PublicId).ToArrayAsync();
            Assert.Equal(defaultAccountIds.Length, demoAccountIds.Length);
            Assert.Empty(defaultAccountIds.Intersect(demoAccountIds));
            Assert.Equal(recipientCount, await fixture.Db.ApplicationConnectorAccountRecipients.CountAsync());
            await AssertAgileCatalogAndRecipientsAsync(fixture.Db, "");
            await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);
            await Assert.ThrowsAsync<TestDataSetConflictException>(() =>
                fixture.TestData.LoadAsync("No mezclar default con Demo", setIdentifier: "default"));

            await fixture.TestData.RemoveAsync("Retirar Demo para volver a default", setIdentifier: "Demo");
            await fixture.TestData.LoadAsync("Volver a default sin perder sus identificadores", setIdentifier: "default");
            fixture.Db.ChangeTracker.Clear();
            await AssertManualPermissionRecipientMappingsAsync(fixture, "_pr1");
            await AssertSatcsMinimumAsync();
            Assert.Equal(defaultAccountIds, await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync());
            Assert.Equal(recipientCount, await fixture.Db.ApplicationConnectorAccountRecipients.CountAsync());
            var preserved = await fixture.Db.AuditLogs.SingleAsync(x => x.Id == historyId);
            Assert.Equal(historyVersion, preserved.RowVersion);
            Assert.Equal(history.Message, preserved.Message);
            Assert.Equal(history.CorrelationId, preserved.CorrelationId);
            await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
