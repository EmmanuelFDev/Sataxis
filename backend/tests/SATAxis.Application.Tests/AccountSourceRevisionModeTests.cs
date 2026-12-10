using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccountSourceRevisionModeTests
{
    [Theory]
    [InlineData(TechnicalConnectionTypes.SqlServer, "Native")]
    [InlineData(TechnicalConnectionTypes.SqlServer, "SqlTable")]
    [InlineData(TechnicalConnectionTypes.SqlServer, "Custom")]
    [InlineData(TechnicalConnectionTypes.PowerShell, "Custom")]
    [InlineData(TechnicalConnectionTypes.CommandLine, "Custom")]
    public async Task SavingFieldsOfOtherTechnologiesOrModesDoesNotChangeIdentity(string type, string mode)
    {
        await using var db = Database();
        var connector = await SeedAsync(db, type, mode);
        var epoch = connector.AccountSourceRevision;
        var scope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        var reader = new AccountDiscoverySourceReader(db, new TestProtector());
        var revision = type == TechnicalConnectionTypes.SqlServer ? (await reader.LoadAsync(connector.Id, default)).Revision : null;
        var config = JsonNode.Parse(connector.OperationalConfigurationJson)!;
        config["baseDn"] = "OU=Otra,DC=ejemplo,DC=invalid";
        config["externalAccountIdType"] = "Tipo ajeno";
        config["accountNamePolicyExpression"] = "{{LastName}}";
        config["mode"] = "QA";
        if (mode != "SqlTable")
        {
            config["accountTableSchema"] = "otro"; config["accountTable"] = "Otra";
            config["accountIdColumn"] = "OtraClave"; config["accountNameColumn"] = "OtroNombre";
        }
        if (mode != "Custom")
        {
            config["lookupByExternalIdCommandTemplate"] = "Consulta que este modo no ejecuta";
            config["lookupByNameCommandTemplate"] = "Otra consulta que este modo no ejecuta";
            config["accountEnumerationQuery"] = "Enumeración que este modo no ejecuta";
        }
        if (type is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine)
            config["accountEnumerationQuery"] = "Enumeración no soportada";
        connector.OperationalConfigurationJson = config.ToJsonString();
        await db.SaveChangesAsync();
        Assert.Equal(epoch, connector.AccountSourceRevision);
        Assert.Equal(scope, ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope);
        if (revision is not null) Assert.Equal(revision, (await reader.LoadAsync(connector.Id, default)).Revision);
    }

    [Theory]
    [InlineData(TechnicalConnectionTypes.SqlServer, "Native", "accountSource", "SqlTable")]
    [InlineData(TechnicalConnectionTypes.SqlServer, "SqlTable", "accountTable", "OtraTabla")]
    [InlineData(TechnicalConnectionTypes.SqlServer, "SqlTable", "accountNameColumn", "OtroNombre")]
    [InlineData(TechnicalConnectionTypes.SqlServer, "Custom", "lookupByExternalIdCommandTemplate", "SELECT 2 AS ExternalAccountId")]
    [InlineData(TechnicalConnectionTypes.SqlServer, "Custom", "accountEnumerationQuery", "SELECT 2 AS ExternalAccountId, N'otro' AS AccountName")]
    [InlineData(TechnicalConnectionTypes.PowerShell, "Custom", "lookupByExternalIdCommandTemplate", "Otro script por ID")]
    [InlineData(TechnicalConnectionTypes.CommandLine, "Custom", "lookupByNameCommandTemplate", "Otro comando por nombre")]
    public async Task FieldsUsedByTheCurrentSourceStillInvalidateAndReturningDoesNotReviveTheOldEpoch(string type, string mode, string key, string value)
    {
        await using var db = Database();
        var connector = await SeedAsync(db, type, mode);
        var original = connector.OperationalConfigurationJson; var epoch = connector.AccountSourceRevision;
        var config = JsonNode.Parse(original)!; config[key] = value;
        connector.OperationalConfigurationJson = config.ToJsonString(); await db.SaveChangesAsync();
        var changed = connector.AccountSourceRevision; Assert.NotEqual(epoch, changed);
        connector.OperationalConfigurationJson = original; await db.SaveChangesAsync();
        Assert.NotEqual(epoch, connector.AccountSourceRevision); Assert.NotEqual(changed, connector.AccountSourceRevision);
    }

    [Fact]
    public async Task ExplicitNativeAndTableDefaultsDoNotCreateAnArtificialSourceChange()
    {
        await using var db = Database();
        var connector = await SeedAsync(db, TechnicalConnectionTypes.SqlServer, "Native");
        connector.OperationalConfigurationJson = "{}"; await db.SaveChangesAsync();
        var epoch = connector.AccountSourceRevision;
        connector.OperationalConfigurationJson = Source("Native"); await db.SaveChangesAsync();
        Assert.Equal(epoch, connector.AccountSourceRevision);
        connector.OperationalConfigurationJson = "{\"accountSource\":\"SqlTable\",\"accountTable\":\"Cuentas\"}";
        await db.SaveChangesAsync(); epoch = connector.AccountSourceRevision;
        connector.OperationalConfigurationJson = Source("SqlTable"); await db.SaveChangesAsync();
        Assert.Equal(epoch, connector.AccountSourceRevision);
    }

    [Fact]
    public async Task EffectiveSqlOverridesAndRedundantAliasesDoNotCountIgnoredDestinationValues()
    {
        await using var db = Database();
        var connector = await SeedAsync(db, TechnicalConnectionTypes.SqlServer, "Native");
        connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = "Server=destino.invalid;Database=Origen" });
        await db.SaveChangesAsync();
        var epoch = connector.AccountSourceRevision; var connectionEpoch = connector.TechnicalConnection.AccountSourceRevision;
        var reader = new AccountDiscoverySourceReader(db, new TestProtector());
        var revision = (await reader.LoadAsync(connector.Id, default)).Revision;
        db.AddRange(new TechnicalConnectionParameter { TechnicalConnectionId = connector.TechnicalConnectionId, Key = "sqlServer", Value = "destino.invalid" },
            new TechnicalConnectionParameter { TechnicalConnectionId = connector.TechnicalConnectionId, Key = "sqlDatabase", Value = "Origen" });
        await db.SaveChangesAsync();
        connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = "Server=ignorado.invalid;Database=Ignorada" });
        await db.SaveChangesAsync();
        Assert.Equal(epoch, connector.AccountSourceRevision);
        Assert.Equal(connectionEpoch, connector.TechnicalConnection.AccountSourceRevision);
        Assert.Equal(revision, (await reader.LoadAsync(connector.Id, default)).Revision);
    }

    [Fact]
    public async Task SharedTableParameterChangesOnlyTheTableConnectorAndNotThePhysicalConnection()
    {
        await using var db = Database();
        var native = await SeedAsync(db, TechnicalConnectionTypes.SqlServer, "Native");
        var table = new Connector { Code = "TABLE", Name = "Tabla", TechnicalConnectionId = native.TechnicalConnectionId,
            OperationalConfigurationJson = Source("SqlTable") };
        var custom = new Connector { Code = "CUSTOM", Name = "Consultas", TechnicalConnectionId = native.TechnicalConnectionId,
            OperationalConfigurationJson = Source("Custom") };
        db.AddRange(table, custom);
        db.Add(new TechnicalConnectionParameter { TechnicalConnectionId = native.TechnicalConnectionId,
            Key = "accountNameColumn", Value = "UserName" });
        await db.SaveChangesAsync();
        var nativeEpoch = native.AccountSourceRevision; var tableEpoch = table.AccountSourceRevision;
        var customEpoch = custom.AccountSourceRevision; var connectionEpoch = native.TechnicalConnection.AccountSourceRevision;
        var parameterId = (await db.TechnicalConnectionParameters.SingleAsync()).Id;
        var connectionId = native.TechnicalConnectionId;
        db.ChangeTracker.Clear();
        var parameter = await db.TechnicalConnectionParameters.SingleAsync(x => x.Id == parameterId);
        parameter.Value = "Login"; await db.SaveChangesAsync();
        Assert.Equal(connectionEpoch, (await db.TechnicalConnections.SingleAsync(x => x.Id == connectionId)).AccountSourceRevision);
        Assert.Equal(nativeEpoch, (await db.Connectors.SingleAsync(x => x.Code == "Native")).AccountSourceRevision);
        Assert.Equal(customEpoch, (await db.Connectors.SingleAsync(x => x.Code == "CUSTOM")).AccountSourceRevision);
        Assert.NotEqual(tableEpoch, (await db.Connectors.SingleAsync(x => x.Code == "TABLE")).AccountSourceRevision);
    }

    [Fact]
    public async Task ReprotectingSqlCredentialsDoesNotChangeTheDestinationButChangingDatabaseDoes()
    {
        var secrets = new TestProtector();
        await using var db = Database(secrets);
        var connector = await SeedAsync(db, TechnicalConnectionTypes.SqlServer, "Native");
        var builder = new SqlConnectionStringBuilder { DataSource = "servidor.invalid", InitialCatalog = "Origen",
            UserID = "prueba", Password = Guid.NewGuid().ToString("N") };
        var parameter = new TechnicalConnectionParameter { TechnicalConnectionId = connector.TechnicalConnectionId,
            Key = "connectionString", IsSensitive = true, Value = secrets.Protect(builder.ConnectionString) };
        db.Add(parameter); await db.SaveChangesAsync();
        var connectionEpoch = connector.TechnicalConnection.AccountSourceRevision; var connectorEpoch = connector.AccountSourceRevision;
        var reader = new AccountDiscoverySourceReader(db, secrets);
        var revision = (await reader.LoadAsync(connector.Id, default)).Revision;
        builder.Password = Guid.NewGuid().ToString("N"); parameter.Value = secrets.Protect(builder.ConnectionString);
        await db.SaveChangesAsync();
        Assert.Equal(connectionEpoch, connector.TechnicalConnection.AccountSourceRevision);
        Assert.Equal(connectorEpoch, connector.AccountSourceRevision);
        Assert.Equal(revision, (await reader.LoadAsync(connector.Id, default)).Revision);
        builder.InitialCatalog = "OtroOrigen"; parameter.Value = secrets.Protect(builder.ConnectionString);
        await db.SaveChangesAsync();
        Assert.NotEqual(connectionEpoch, connector.TechnicalConnection.AccountSourceRevision);
        Assert.NotEqual(revision, (await reader.LoadAsync(connector.Id, default)).Revision);
    }

    private static SataxisDbContext Database(IConfigurationSecretProtector? secrets = null) => new(
        new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase("identity-modes-" + Guid.NewGuid().ToString("N")).Options,
        configurationSecrets: secrets);

    private static async Task<Connector> SeedAsync(SataxisDbContext db, string type, string mode)
    {
        var platform = new TechnicalPlatform { Code = "SOURCE", Name = "Origen" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONNECTION", Name = "Conexión", TechnicalPlatformId = platform.Id,
            Type = type, ConfigurationJson = "{}" };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = mode, Name = mode, TechnicalConnectionId = connection.Id, OperationalConfigurationJson = Source(mode) };
        db.Add(connector); await db.SaveChangesAsync();
        return await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
    }

    private static string Source(string mode) => JsonSerializer.Serialize(new { accountSource = mode,
        accountTable = "Cuentas", accountIdColumn = "Id", accountNameColumn = "UserName",
        lookupByExternalIdCommandTemplate = "SELECT 1 AS ExternalAccountId", lookupByNameCommandTemplate = "SELECT 1 AS ExternalAccountId",
        accountEnumerationQuery = "SELECT 1 AS ExternalAccountId, N'prueba' AS AccountName" });

    private sealed class TestProtector : IConfigurationSecretProtector
    {
        private readonly Dictionary<string, string> values = [];
        public bool IsProtected(string? value) => value is not null && values.ContainsKey(value);
        public string Protect(string? value) { var key = "sataxis:test:" + Guid.NewGuid().ToString("N"); values[key] = value ?? ""; return key; }
        public string Unprotect(string? value) => value is not null && values.TryGetValue(value, out var plain) ? plain : value ?? "";
    }
}
