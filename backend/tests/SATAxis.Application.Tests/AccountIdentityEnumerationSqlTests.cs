using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.Services;
using Xunit;
using Xunit.Abstractions;
using System.Diagnostics;

namespace SATAxis.Application.Tests;

public sealed class AccountIdentityEnumerationSqlTests(ITestOutputHelper output)
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReadsEveryIdentityIncludingInactiveAndWithoutPermissionsBeyondOldRowLimit()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.DiscoveryAccounts (Id int NOT NULL PRIMARY KEY, UserName nvarchar(100) NOT NULL, Active bit NOT NULL, UnusedDetail nvarchar(max));
            WITH Numbers AS (SELECT TOP (50017) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b)
            INSERT dbo.DiscoveryAccounts (Id,UserName,Active) SELECT n,CONCAT(N'cuenta',n),0 FROM Numbers;
            """);
        var reader = new ExternalSqlReadService();
        var configuration = Configuration(db.Database.GetConnectionString()!, "SqlTable");
        var ids = new HashSet<string>();
        var timer = Stopwatch.StartNew();
        var allocatedBefore = GC.GetTotalAllocatedBytes();
        long? firstIdentityMilliseconds = null;
        await foreach (var identity in reader.EnumerateAccountIdentitiesAsync(configuration))
        {
            firstIdentityMilliseconds ??= timer.ElapsedMilliseconds;
            Assert.Equal("Account", identity.Kind);
            Assert.Equal("cuenta" + identity.ExternalId, identity.Name);
            Assert.True(ids.Add(identity.ExternalId));
        }
        Assert.Equal(50017, ids.Count);
        Assert.Contains("50017", ids);
        output.WriteLine($"Lectura mínima SQL aislada: {ids.Count} identidades; primera fila {firstIdentityMilliseconds} ms; total {timer.ElapsedMilliseconds} ms; asignaciones administradas {(GC.GetTotalAllocatedBytes() - allocatedBefore) / 1024 / 1024} MiB (incluye lector, comprobaciones y conjunto de IDs de esta prueba). No mide SAT/AD real ni la comparación Regex.");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PreservesCaseAndOriginalNamesAndDoesNotTurnBadIdentityIntoSuccessfulCompletion()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.DiscoveryAccounts (Id int NOT NULL, UserName nvarchar(100) NULL);
            INSERT dbo.DiscoveryAccounts VALUES(1,N'JPerez'),(2,N'jperez'),(3,N' nova\jperez ');
            """);
        var reader = new ExternalSqlReadService();
        var configuration = Configuration(db.Database.GetConnectionString()!, "SqlTable");
        var identities = new List<EnumeratedAccountIdentity>();
        await foreach (var identity in reader.EnumerateAccountIdentitiesAsync(configuration)) identities.Add(identity);
        Assert.Equal(3, identities.Count);
        Assert.Contains(identities, i => i.Name == "JPerez");
        Assert.Contains(identities, i => i.Name == "jperez");
        Assert.Contains(identities, i => i.Name == " nova\\jperez ");
        await db.Database.ExecuteSqlRawAsync("INSERT dbo.DiscoveryAccounts VALUES(4,NULL);");
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var identity in reader.EnumerateAccountIdentitiesAsync(configuration)) { }
        });
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NativeAccountsWithoutLoginAreEnumeratedWithoutPermissionJoin()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [discovery_no_access] WITHOUT LOGIN;");
        var identities = new List<EnumeratedAccountIdentity>();
        await foreach (var identity in new ExternalSqlReadService().EnumerateAccountIdentitiesAsync(Configuration(db.Database.GetConnectionString()!, "Native")))
            identities.Add(identity);
        var account = Assert.Single(identities, i => i.Name == "discovery_no_access");
        Assert.Equal("Account", account.Kind);
        Assert.Contains(identities, i => i.Kind == "System");
        await db.Database.ExecuteSqlRawAsync("DROP USER [discovery_no_access]; CREATE USER [discovery_no_access] WITHOUT LOGIN;");
        var recreated = new List<EnumeratedAccountIdentity>();
        await foreach (var identity in new ExternalSqlReadService().EnumerateAccountIdentitiesAsync(Configuration(db.Database.GetConnectionString()!, "Native")))
            recreated.Add(identity);
        Assert.NotEqual(account.ExternalId, Assert.Single(recreated, i => i.Name == "discovery_no_access").ExternalId);
    }

    [Fact]
    public void GeneratedTableReadIsMinimalAndHasNoTargetFilterRowLimitOrPermissionJoin()
    {
        var query = ExternalSqlReadService.BuildAccountEnumerationQuery(new Dictionary<string, string>
        { ["accountSource"] = "SqlTable", ["accountTable"] = "Users]Archive", ["accountIdColumn"] = "Key", ["accountNameColumn"] = "Login" });
        Assert.Equal("SELECT CONVERT(nvarchar(max), [Key]) AS ExternalAccountId, CONVERT(nvarchar(max), [Login]) AS AccountName FROM [dbo].[Users]]Archive];", query);
    }

    private static string Configuration(string connectionString, string source) => JsonSerializer.Serialize(new
    {
        connectionString, accountSource = source, accountTable = "DiscoveryAccounts", accountIdColumn = "Id", accountNameColumn = "UserName"
    });
}
