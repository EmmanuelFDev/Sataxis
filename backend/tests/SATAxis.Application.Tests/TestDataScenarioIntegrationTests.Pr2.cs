using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TestData.Sets.Pr2;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Fact]
    public async Task Pr2CopiesDefaultWithIndependentIdsAndAllRenamedExternalDestinations()
    {
        await using var source = await TestFixture.CreateAsync();
        await using var target = await TestFixture.CreateAsync(includeDemo: true, includePr2: true);
        var original = await source.TestData.LoadAsync("Definición PR1 para comparar");
        var copy = await target.TestData.LoadAsync("Definición PR2 para comparar", setIdentifier: " pr2 ");
        Assert.Equal("Default (Prueba 1 - PR1)", original.SetName);
        Assert.Equal("PR2", copy.SetIdentifier);
        Assert.Equal("Prueba 2 - PR2", copy.SetName);
        Assert.Equal(original.People, copy.People);
        Assert.Equal(original.Permissions, copy.Permissions);
        Assert.Equal(original.Roles, copy.Roles);
        Assert.Equal(194, copy.People);
        Assert.Equal(517, await target.Db.Accounts.CountAsync());
        Assert.Equal(new[] { "default", "Demo", "PR2" }, target.TestData.GetSets().Select(set => set.Identifier));
        Assert.Empty((await CopyManagedPublicIdsAsync(source.Db)).Intersect(await CopyManagedPublicIdsAsync(target.Db)));
        Assert.All(await target.Db.Accounts.ToArrayAsync(), account =>
        {
            Assert.DoesNotContain("pr1", account.Username, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("pr2", account.Username, StringComparison.OrdinalIgnoreCase);
        });
        foreach (var connection in await target.Db.TechnicalConnections.ToArrayAsync())
        {
            Assert.DoesNotContain("pr1", connection.ConfigurationJson, StringComparison.OrdinalIgnoreCase);
        }
        var rows = (await CopyDefinitionRowsAsync(target.Db)).Select(row =>
            System.Text.RegularExpressions.Regex.Replace(
                System.Text.RegularExpressions.Regex.Replace(row, "_pr2", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
                "pr2_", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(await CopyDefinitionRowsAsync(source.Db), rows);
        var ad = await target.Db.Connectors.SingleAsync(connector => connector.Code == "AD_NOVA");
        Assert.Contains("OU=SATAxis_PR2", ad.OperationalConfigurationJson);
        Assert.Equal(4, await target.Db.Accounts.CountAsync(account => account.Username.EndsWith("_PR2")));
        Assert.Equal(1, TestDataScenarioPolicy.ScenarioRevision);
        Assert.True(await target.Db.SystemParameters.AnyAsync(parameter => parameter.Key == "TestData.PR2.Manifest"));
        Assert.False(await target.Db.SystemParameters.AnyAsync(parameter => parameter.Key == "DemoDataManifest"));
    }

    [LiveSqlServerFact, Trait("Category", "ExtendedScenario")]
    public async Task Pr2SqlLoadRemoveReloadPreservesForeignRecordsAndOwnPublicIds()
    {
        var connectionString = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = "SATAxisDemoOriginTest_" + Guid.NewGuid().ToString("N"),
            IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(connectionString,
            sql => sql.CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        await using var fixture = await TestFixture.CreateAsync(databaseOptions: options, includePr2: true);
        var foreign = new Person { EmployeeNumber = "AJENA-PR2", FirstName = "Persona", LastName = "Ajena" };
        fixture.Db.Persons.Add(foreign);
        var foreignHistoryId = Guid.NewGuid();
        fixture.Db.NotificationOccurrences.Add(new NotificationOccurrence
        {
            PublicId = foreignHistoryId, EventKey = "historia-ajena-pr2", SourceType = "History",
            SourceId = Guid.NewGuid(), Kind = "ProcessResult", Title = "Historial ajeno conservado",
            OccurredAt = DateTimeOffset.UtcNow, PermissionModule = "system-parameters"
        });
        await fixture.Db.SaveChangesAsync();
        var first = await fixture.TestData.LoadAsync("Primera carga PR2", setIdentifier: "PR2");
        Assert.True(first.IsLoaded);
        var destinations = new Dictionary<string, (string Key, string Value)>
        {
            ["AD_NOVA_CONNECTION"] = ("baseDn", "OU=SATAxis_PR2,DC=nova,DC=com,DC=ar"),
            ["SATAXIS-TEST-CONN-COMM-SQL-CONNECTION"] = ("sqlDatabase", "BancoFederalGestionComercial_PR2"),
            ["SQL_SAT_CONTROL_STAGE_CONNECTION"] = ("sqlDatabase", "SATCS_PR2"),
            ["SQL_SW_SECURITY"] = ("sqlDatabase", "SoftwareSecurity_PR2")
        };
        foreach (var destination in destinations)
        {
            var connection = await fixture.Db.TechnicalConnections.SingleAsync(item => item.Code == destination.Key);
            using var json = JsonDocument.Parse(connection.ConfigurationJson);
            Assert.Equal(destination.Value.Value, json.RootElement.GetProperty(destination.Value.Key).GetString());
        }
        var ids = (await CopyManagedPublicIdsAsync(fixture.Db)).Order().ToArray();
        await fixture.TestData.LoadAsync("Repetición PR2", setIdentifier: "PR2");
        Assert.Equal(ids, (await CopyManagedPublicIdsAsync(fixture.Db)).Order().ToArray());
        await fixture.TestData.RemoveAsync("Retiro PR2", setIdentifier: "PR2");
        fixture.Db.ChangeTracker.Clear();
        Assert.Equal(foreign.PublicId, (await fixture.Db.Persons.SingleAsync()).PublicId);
        Assert.Equal("Historial ajeno conservado", (await fixture.Db.NotificationOccurrences.AsNoTracking()
            .SingleAsync(occurrence => occurrence.PublicId == foreignHistoryId)).Title);
        Assert.False((await fixture.TestData.GetStatusAsync()).HasManagedRecords);
        var second = await fixture.TestData.LoadAsync("Recarga PR2", setIdentifier: "PR2");
        Assert.True(second.IsLoaded);
        Assert.Equal("Historial ajeno conservado", (await fixture.Db.NotificationOccurrences.AsNoTracking()
            .SingleAsync(occurrence => occurrence.PublicId == foreignHistoryId)).Title);
        Assert.Equal(ids, (await CopyManagedPublicIdsAsync(fixture.Db)).Order().ToArray());
        await fixture.TestData.RemoveAsync("Retiro final PR2", setIdentifier: "PR2");
        fixture.Db.ChangeTracker.Clear();
        Assert.Equal(foreign.PublicId, (await fixture.Db.Persons.SingleAsync()).PublicId);
        Assert.Equal("Historial ajeno conservado", (await fixture.Db.NotificationOccurrences.AsNoTracking()
            .SingleAsync(occurrence => occurrence.PublicId == foreignHistoryId)).Title);
    }
}
