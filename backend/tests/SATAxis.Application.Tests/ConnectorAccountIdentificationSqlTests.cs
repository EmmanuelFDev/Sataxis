using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ConnectorAccountIdentificationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IdentityBelongsToOneConnectorAndItsConnection()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "IDENTITY", Name = "Plataforma de prueba" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL aislado",
            Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
        var otherConnection = new TechnicalConnection { Code = "OTHER", Name = "Otro destino",
            Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
        var account = new Account { Username = "usuario", TechnicalPlatformId = platform.Id };
        var otherAccount = new Account { Username = "otro", TechnicalPlatformId = platform.Id };
        db.AddRange(connection, otherConnection, account, otherAccount);
        await db.SaveChangesAsync();
        var native = new Connector { Code = "NATIVE", Name = "Nativo", TechnicalConnectionId = connection.Id };
        var table = new Connector { Code = "TABLE", Name = "Tabla", TechnicalConnectionId = connection.Id };
        db.AddRange(native, table);
        await db.SaveChangesAsync();
        AccountTechnicalConnection Identity(long accountId, long connectorId, long connectionId) => new()
        {
            AccountId = accountId, ConnectorId = connectorId, TechnicalConnectionId = connectionId,
            ExternalAccountId = "ID-1", ExternalAccountIdType = "ExternalId", ExternalScope = "origen"
        };
        db.AddRange(Identity(account.Id, native.Id, connection.Id), Identity(account.Id, table.Id, connection.Id));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.AccountTechnicalConnections.CountAsync(x => x.AccountId == account.Id));
        db.Add(Identity(account.Id, native.Id, connection.Id));
        var duplicateAccount = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.IsType<DbUpdateException>(duplicateAccount.InnerException);
        Assert.True(duplicateAccount.GetBaseException() is SqlException { Number: 2601 or 2627 });
        db.ChangeTracker.Clear();
        db.Add(Identity(otherAccount.Id, native.Id, connection.Id));
        var duplicateIdentity = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.IsType<DbUpdateException>(duplicateIdentity.InnerException);
        Assert.True(duplicateIdentity.GetBaseException() is SqlException { Number: 2601 or 2627 });
        db.ChangeTracker.Clear();
        var mismatchedConnection = Identity(otherAccount.Id, table.Id, otherConnection.Id);
        mismatchedConnection.ExternalAccountId = "ID-OTRA-CONEXION";
        db.Add(mismatchedConnection);
        var invalidConnection = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.IsType<DbUpdateException>(invalidConnection.InnerException);
        Assert.True(invalidConnection.GetBaseException() is SqlException { Number: 547 });
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.AccountTechnicalConnections.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NativeIdentitySurvivesRenameAndDetectsRecreation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connector = await SeedConnectorAsync(db, "{}");
        var definition = ConnectorAccountIdentification.From(connector, 0);
        await db.Database.ExecuteSqlRawAsync("CREATE USER [usuario.original] WITHOUT LOGIN;");
        var original = await QueryAsync(db, definition.LookupByNameCommandTemplate, "@UserName", "usuario.original");
        Assert.Single(original);
        await db.Database.ExecuteSqlRawAsync("ALTER USER [usuario.original] WITH NAME = [usuario.renombrado];");
        var renamed = await QueryAsync(db, definition.LookupByExternalIdCommandTemplate, "@ExternalAccountId", original[0].Id);
        Assert.Equal(("usuario.renombrado", original[0].Id), (Assert.Single(renamed).Name, renamed[0].Id));
        await db.Database.ExecuteSqlRawAsync("DROP USER [usuario.renombrado]; CREATE USER [usuario.renombrado] WITHOUT LOGIN;");
        Assert.Empty(await QueryAsync(db, definition.LookupByExternalIdCommandTemplate, "@ExternalAccountId", original[0].Id));
        var recreated = Assert.Single(await QueryAsync(db, definition.LookupByNameCommandTemplate, "@UserName", "usuario.renombrado"));
        Assert.NotEqual(original[0].Id, recreated.Id);
        Assert.Empty(await QueryAsync(db, definition.LookupByNameCommandTemplate, "@UserName", "'; DROP USER [usuario.renombrado];--"));
        Assert.Single(await QueryAsync(db, definition.LookupByNameCommandTemplate, "@UserName", "usuario.renombrado"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TableIdentityUsesItsKeyAndReturnsAmbiguityWithoutTruncation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.Cuentas (Id nvarchar(400) NOT NULL, Usuario nvarchar(450) NOT NULL); INSERT dbo.Cuentas VALUES (N'1', N'igual'), (N'2', N'igual'), (REPLICATE(N'x', 300), N'largo');");
        var connector = await SeedConnectorAsync(db, "{\"accountSource\":\"SqlTable\",\"accountTable\":\"Cuentas\",\"accountNameColumn\":\"Usuario\"}");
        var definition = ConnectorAccountIdentification.From(connector, 0);
        Assert.Equal(2, (await QueryAsync(db, definition.LookupByNameCommandTemplate, "@UserName", "igual")).Count);
        Assert.Equal("1", Assert.Single(await QueryAsync(db, definition.LookupByExternalIdCommandTemplate, "@ExternalAccountId", "1")).Id);
        Assert.Equal(300, Assert.Single(await QueryAsync(db, definition.LookupByNameCommandTemplate, "@UserName", "largo")).Id.Length);
    }

    private static async Task<Connector> SeedConnectorAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, string configuration)
    {
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL aislado" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL aislado",
            Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "SQL", Name = "Conector aislado", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = configuration };
        db.Add(connector);
        await db.SaveChangesAsync();
        return await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == connector.Id);
    }

    private static async Task<List<(string Id, string Name)>> QueryAsync(SATAxis.Infrastructure.Data.SataxisDbContext db,
        string query, string parameter, string value)
    {
        await using var connection = new SqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add(parameter, System.Data.SqlDbType.NVarChar, -1).Value = value;
        var rows = new List<(string, string)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows.Add((reader.GetString(0), reader.GetString(1)));
        return rows;
    }
}
