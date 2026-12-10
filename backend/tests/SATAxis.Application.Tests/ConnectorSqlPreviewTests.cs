using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ConnectorSqlPreviewTests
{
    [Theory, Trait("Category", "LiveConnector")]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 3)]
    [InlineData(15, 0)]
    public async Task TablePreviewCountsAccountsSeparatelyFromAccessesAndPersistsTheSample(int users, int accesses)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.PreviewUsers (UserID nvarchar(100) NOT NULL PRIMARY KEY);
            CREATE TABLE dbo.PreviewAccesses (UserID nvarchar(100) NOT NULL, RolID int NOT NULL, SisID int NOT NULL);
            """);
        for (var index = 0; index < users; index++)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.PreviewUsers VALUES ({"usuario" + index});");
        for (var index = 0; index < accesses; index++)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.PreviewAccesses VALUES (N'usuario0',{index},1);");

        var configuration = new Dictionary<string, object?>
        {
            ["connectionString"] = db.Database.GetConnectionString(), ["accountSource"] = "SqlTable",
            ["accountTable"] = "PreviewUsers", ["accountIdColumn"] = "UserID", ["accountNameColumn"] = "UserID",
            ["mechanisms"] = JsonSerializer.Serialize(new[] { new ConnectorAccessMechanismConfiguration
            {
                Id = Guid.NewGuid(), Name = "Accesos de prueba", Kind = "SqlEntitlementTable",
                Schema = "dbo", Table = "PreviewAccesses", AccountColumn = "UserID", AccessColumn = "RolID", ApplicationColumn = "SisID"
            } }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        };
        var reader = new ExternalSqlReadService();
        var preview = await reader.PreviewAsync(configuration);
        Assert.Equal(Math.Min(users, 10), preview.UserCount);
        Assert.Equal(accesses, preview.AccessCount);
        Assert.Equal(Math.Min(users, 10) + accesses, preview.SampleRows.Count);
        Assert.DoesNotContain(preview.Rows, row => Equals(row["UserName"], "usuario1"));
        Assert.Equal(Math.Min(users, 10), preview.SampleRows.Count(row => Equals(row["tipo"], "Usuario SQL")));
        Assert.Equal(accesses, preview.SampleRows.Count(row => Equals(row["tipo"], "Acceso SQL")));
        Assert.Contains(preview.Activity, message => message.Contains("los contadores describen la muestra"));

        var platform = new TechnicalPlatform { Code = "PREVIEW_SQL", Name = "SQL de prueba" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "PREVIEW_SQL", Name = "Conexión de prueba", Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id, ConfigurationJson = JsonSerializer.Serialize(new
            {
                sqlServer = new SqlConnectionStringBuilder(db.Database.GetConnectionString()).DataSource,
                sqlDatabase = new SqlConnectionStringBuilder(db.Database.GetConnectionString()).InitialCatalog,
                sqlIntegratedSecurity = true, sqlTrustServerCertificate = true
            })
        };
        db.Add(connection);
        await db.SaveChangesAsync();
        var operational = configuration.Where(pair => pair.Key != "connectionString").ToDictionary(pair => pair.Key, pair => pair.Value);
        // Los mecanismos operativos se guardan como array JSON, igual que en el formulario.
        operational["mechanisms"] = JsonSerializer.Deserialize<JsonElement>((string)configuration["mechanisms"]!);
        var connector = new Connector
        {
            Code = "PREVIEW_SQL", Name = "Conector de prueba", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(operational)
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        var console = new ConnectorConsoleApplicationService(db, reader, null!, PartialUpdateSqlFixture.Audit(db));
        var response = await console.PreviewAsync(connector.PublicId, null);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var json = JsonSerializer.SerializeToElement(response.Value);
        Assert.Equal(Math.Min(users, 10), json.GetProperty("userCount").GetInt32());
        Assert.Equal(accesses, json.GetProperty("accessCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("groupCount").ValueKind);
        var run = await db.ConnectorRuns.SingleAsync();
        Assert.Equal(Math.Min(users, 10) + accesses, run.RecordsRead);
        Assert.Equal(ConnectorRunStatuses.Completed, run.Status);
        Assert.Equal(users, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.PreviewUsers").SingleAsync());
        Assert.Equal(accesses, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.PreviewAccesses").SingleAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NativePreviewIncludesAnAccountWithoutRolesAndKeepsAccessRowsSeparate()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [preview_without_roles] WITHOUT LOGIN;");
        var result = await new ExternalSqlReadService().PreviewAsync(new Dictionary<string, object?>
        {
            ["connectionString"] = db.Database.GetConnectionString(), ["accountSource"] = "Native"
        });
        Assert.Contains(result.AccountSample!, account => account.Name == "preview_without_roles" && account.Kind == "Account");
        Assert.Contains(result.SampleRows, row => Equals(row["UserName"], "preview_without_roles") && Equals(row["tipo"], "Usuario SQL"));
        Assert.Equal(result.Rows.Count, result.AccessCount);
    }
}
