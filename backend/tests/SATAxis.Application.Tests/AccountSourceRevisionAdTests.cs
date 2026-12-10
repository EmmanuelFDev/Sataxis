using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccountSourceRevisionAdTests
{
    [Fact]
    public async Task SavingGenericSqlDefaultsAndANamingPolicyDoesNotChangeDirectoryIdentityScope()
    {
        await using var db = CreateDatabase();
        var connector = await SeedAsync(db);
        var reader = new AccountDiscoverySourceReader(db, new TestProtector());
        var before = await reader.LoadAsync(connector.Id, default);
        var connectorEpoch = connector.AccountSourceRevision;
        var connectionEpoch = connector.TechnicalConnection.AccountSourceRevision;
        var config = JsonNode.Parse(connector.OperationalConfigurationJson)!;
        config["accountNamePolicyExpression"] = "{{MainAccountName}}";
        config["accountSource"] = "Native";
        config["externalAccountIdType"] = "ExternalId";
        config["accountTableSchema"] = "dbo";
        config["accountTable"] = "";
        config["accountIdColumn"] = "Id";
        config["accountNameColumn"] = "UserName";
        config["accountEnumerationQuery"] = "";
        config["lookupByExternalIdCommandTemplate"] = "";
        config["lookupByNameCommandTemplate"] = "";
        connector.OperationalConfigurationJson = config.ToJsonString();
        await db.SaveChangesAsync();
        Assert.Equal(connectorEpoch, connector.AccountSourceRevision);
        Assert.Equal(connectionEpoch, connector.TechnicalConnection.AccountSourceRevision);
        var after = await reader.LoadAsync(connector.Id, default);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(before.Identification.ExternalAccountScope, after.Identification.ExternalAccountScope);
        db.Add(new TechnicalConnectionParameter { TechnicalConnectionId = connector.TechnicalConnectionId,
            Key = "accountTableSchema", Value = "dbo" });
        await db.SaveChangesAsync();
        Assert.Equal(connectionEpoch, connector.TechnicalConnection.AccountSourceRevision);
        Assert.Equal(before.Revision, (await reader.LoadAsync(connector.Id, default)).Revision);
    }

    [Theory]
    [InlineData("baseDn", "OU=Otra,DC=ejemplo,DC=invalid")]
    [InlineData("server", "otro-directorio.invalid")]
    [InlineData("ldapServer", "otro-directorio.invalid")]
    [InlineData("port", "636")]
    [InlineData("accountAttribute", "userPrincipalName")]
    [InlineData("domainDns", "otro.invalid")]
    public async Task RealDirectorySourceChangesStillRotateTheScopeEvenAfterReturning(string key, string value)
    {
        await using var db = CreateDatabase();
        var connector = await SeedAsync(db);
        var original = connector.OperationalConfigurationJson;
        var originalEpoch = connector.AccountSourceRevision;
        var originalScope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        var config = JsonNode.Parse(original)!; config[key] = value;
        connector.OperationalConfigurationJson = config.ToJsonString();
        await db.SaveChangesAsync();
        var changedScope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        Assert.NotEqual(originalEpoch, connector.AccountSourceRevision);
        Assert.NotEqual(originalScope, changedScope);
        connector.OperationalConfigurationJson = original;
        await db.SaveChangesAsync();
        Assert.NotEqual(originalEpoch, connector.AccountSourceRevision);
        Assert.NotEqual(originalScope, ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope);
        Assert.NotEqual(changedScope, ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope);
    }

    private static SataxisDbContext CreateDatabase() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("directory-source-" + Guid.NewGuid().ToString("N")).Options);

    private static async Task<Connector> SeedAsync(SataxisDbContext db)
    {
        var platform = new TechnicalPlatform { Code = "AD", Name = "Directorio" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "AD", Name = "AD", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap, ConfigurationJson = "{\"server\":\"directorio.invalid\"}" };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "AD", Name = "Directorio", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = "{\"baseDn\":\"DC=ejemplo,DC=invalid\",\"accountNamePolicyMode\":\"Custom\",\"accountNamePolicyExpression\":\"{{FirstName}}\"}" };
        db.Add(connector); await db.SaveChangesAsync();
        return await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
    }

    private sealed class TestProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? value) => value ?? "";
        public string Unprotect(string? value) => value ?? "";
    }
}
