using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Fact]
    public async Task SoftwareSecurityDefinitionMatchesLocalCatalogAndImportedAccess()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Verificar la definición local de SoftwareSecurity");
        await AssertSoftwareSecurityDefinitionAsync(fixture);
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task SoftwareSecurityExistingDefinitionAndProtectedCredentialSurviveRemovalReloadSql()
    {
        var databaseName = "SATAxisDemoOriginTest_" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer($"Server=localhost;Database={databaseName};Integrated Security=True;Encrypt=False",
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
        await fixture.TestData.LoadAsync("Preparar el catálogo local existente");
        var db = fixture.Db;
        var connection = await db.TechnicalConnections.SingleAsync(connection => connection.Code == "SQL_SW_SECURITY");
        var connector = await db.Connectors.SingleAsync(connector => connector.Code == "SQL_SW_SECURITY");
        var protector = SoftwareSecurityTestProtector();
        const string credential = "credencial-ficticia-softwaresecurity";
        db.TechnicalConnectionParameters.Add(new TechnicalConnectionParameter
        {
            TechnicalConnectionId = connection.Id, Key = "password", Value = protector.Protect(credential),
            ValueType = "Secret", IsSensitive = true, Description = "Credencial ficticia de la prueba"
        });

        // Reproducir la instancia actual: definición local aún fuera del manifiesto antiguo.
        var manifestParameter = await db.SystemParameters.SingleAsync(parameter => parameter.Key == "DemoDataManifest");
        var manifest = JsonNode.Parse(manifestParameter.Value)!.AsObject();
        foreach (var (type, id) in new[] { (nameof(TechnicalConnection), connection.Id), (nameof(Connector), connector.Id) })
        {
            var ids = manifest["Entities"]![type]!.AsArray();
            var entry = ids.Single(node => node!.GetValue<long>() == id);
            ids.Remove(entry);
        }
        manifestParameter.Value = manifest.ToJsonString();
        await db.SaveChangesAsync();

        await fixture.TestData.RemoveAsync("Retirar la definición existente junto con su plataforma del set");
        Assert.False(await db.TechnicalConnections.IgnoreQueryFilters().AnyAsync(connection => connection.Code == "SQL_SW_SECURITY"));
        Assert.False(await db.Connectors.IgnoreQueryFilters().AnyAsync(connector => connector.Code == "SQL_SW_SECURITY"));
        var savedProfile = await db.SystemParameters.SingleAsync(parameter => parameter.Key == "TestDataSoftwareSecurityConnectionProtected");
        Assert.True(savedProfile.IsSensitive);
        Assert.True(protector.IsProtected(savedProfile.Value));
        Assert.DoesNotContain(credential, savedProfile.Value, StringComparison.Ordinal);

        await fixture.TestData.LoadAsync("Recargar SoftwareSecurity conservando su credencial protegida");
        await AssertSoftwareSecurityDefinitionAsync(fixture);
        var parameter = await db.TechnicalConnectionParameters.SingleAsync(parameter =>
            parameter.TechnicalConnection!.Code == "SQL_SW_SECURITY" && parameter.Key == "password");
        Assert.True(parameter.IsSensitive);
        Assert.True(protector.IsProtected(parameter.Value));
        Assert.Equal(credential, protector.Unprotect(parameter.Value));
    }

    [Fact]
    public async Task SoftwareSecurityUsesItsProtectedFileAndCodeDestinationWithoutExternalAccess()
    {
        var path = Path.Combine(Path.GetTempPath(), "sataxis-softwaresecurity-" + Guid.NewGuid().ToString("N") + ".protected");
        var protector = SoftwareSecurityTestProtector();
        const string credential = "credencial-ficticia-perfil-softwaresecurity";
        var saved = new
        {
            Type = "SqlServer",
            ConfigurationJson = JsonSerializer.Serialize(new
            {
                sqlServer = "destino-anterior.invalid", sqlDatabase = "BaseAnterior",
                username = "usuario-prueba", sqlIntegratedSecurity = false, sqlEncrypt = false,
                sqlTrustServerCertificate = true
            }),
            Parameters = new[]
            {
                new { Key = "password", Value = protector.Protect(credential), ValueType = "Secret",
                    IsSensitive = true, Description = "Credencial ficticia de la prueba" },
                new { Key = "SQLSERVER", Value = "otro-destino.invalid", ValueType = "String",
                    IsSensitive = false, Description = "Destino anterior de la prueba" }
            }
        };
        try
        {
            await File.WriteAllTextAsync(path, protector.Protect(JsonSerializer.Serialize(saved)));
            await using var fixture = await TestFixture.CreateAsync(softwareSecurityProfilePath: path);
            await fixture.TestData.LoadAsync("SoftwareSecurity desde un perfil protegido en una base vacía");
            var connection = await fixture.Db.TechnicalConnections.SingleAsync(connection => connection.Code == "SQL_SW_SECURITY");
            using var configuration = JsonDocument.Parse(connection.ConfigurationJson);
            Assert.Equal("128.128.10.63", configuration.RootElement.GetProperty("sqlServer").GetString());
            Assert.Equal("SoftwareSecurity_PR1", configuration.RootElement.GetProperty("sqlDatabase").GetString());
            Assert.Equal("usuario-prueba", configuration.RootElement.GetProperty("username").GetString());
            Assert.False(configuration.RootElement.GetProperty("sqlEncrypt").GetBoolean());
            Assert.False(configuration.RootElement.TryGetProperty("password", out _));
            var parameter = Assert.Single(await fixture.Db.TechnicalConnectionParameters
                .Where(parameter => parameter.TechnicalConnectionId == connection.Id).ToArrayAsync());
            Assert.Equal("password", parameter.Key);
            Assert.Equal(credential, protector.Unprotect(parameter.Value));
            Assert.DoesNotContain(credential, await File.ReadAllTextAsync(path), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static ConfigurationSecretProtector SoftwareSecurityTestProtector() => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva"
        }).Build());

    private static async Task AssertSoftwareSecurityDefinitionAsync(TestFixture fixture)
    {
        var db = fixture.Db;
        var connection = await db.TechnicalConnections.SingleAsync(connection => connection.Code == "SQL_SW_SECURITY");
        var connector = await db.Connectors.SingleAsync(connector => connector.Code == "SQL_SW_SECURITY");
        Assert.Equal(new Guid("4e71dbc6-a5ba-48a0-8d71-a52ad8002379"), connection.PublicId);
        Assert.Equal("SQL Server - SoftwareSecurity", connection.Name);
        Assert.Equal("SqlServer", connection.Type);
        Assert.Equal("Active", connection.Status);
        Assert.Equal("PLAT_SQL_SERVER", await db.TechnicalPlatforms.Where(platform => platform.Id == connection.TechnicalPlatformId)
            .Select(platform => platform.Code).SingleAsync());
        using var configuration = JsonDocument.Parse(connection.ConfigurationJson);
        Assert.Equal("128.128.10.63", configuration.RootElement.GetProperty("sqlServer").GetString());
        Assert.Equal("SoftwareSecurity_PR1", configuration.RootElement.GetProperty("sqlDatabase").GetString());
        Assert.Equal("sa_ejemplo", configuration.RootElement.GetProperty("username").GetString());
        Assert.Equal("Manual", configuration.RootElement.GetProperty("credentialSource").GetString());
        Assert.True(configuration.RootElement.GetProperty("sqlEncrypt").GetBoolean());
        Assert.True(configuration.RootElement.GetProperty("sqlTrustServerCertificate").GetBoolean());
        Assert.False(configuration.RootElement.GetProperty("sqlIntegratedSecurity").GetBoolean());
        Assert.False(configuration.RootElement.TryGetProperty("password", out _));
        Assert.Equal(new Guid("ee5a5bad-d8fb-47ed-b1a5-f20b4d7094a8"), connector.PublicId);
        Assert.Equal("SQL Server - SoftwareSecurity", connector.Name);
        Assert.Equal(connection.Id, connector.TechnicalConnectionId);
        Assert.Equal("Active", connector.Status);
        Assert.False(connector.ReadOnlyMode);
        Assert.True(connector.SupportsRemediation);
        using var operational = JsonDocument.Parse(connector.OperationalConfigurationJson);
        var fields = operational.RootElement;
        Assert.Equal("Production", fields.GetProperty("mode").GetString());
        Assert.Equal("", fields.GetProperty("applicationCode").GetString());
        Assert.Equal("SqlTable", fields.GetProperty("accountSource").GetString());
        Assert.Equal("Usuarios", fields.GetProperty("accountTable").GetString());
        Assert.Equal("UserID", fields.GetProperty("accountIdColumn").GetString());
        Assert.Equal("UserID", fields.GetProperty("accountNameColumn").GetString());
        Assert.Equal("{{MainAccountName}}", fields.GetProperty("accountNamePolicyExpression").GetString());
        Assert.Equal("1860b255db1d47faabe91748450e8e15", fields.GetProperty("accountNamePolicyRevision").GetString());
        var mechanism = Assert.Single(ConnectorAccessMechanisms.Read(connector));
        Assert.Equal(new Guid("6402e717-3bd3-46f1-9123-ecbcd9e09d45"), mechanism.Id);
        Assert.Equal("dbo", mechanism.Schema);
        Assert.Equal("RoleUsuarios", mechanism.Table);
        Assert.Equal("UserID", mechanism.AccountColumn);
        Assert.Equal("RolID", mechanism.AccessColumn);
        Assert.Equal("SisID", mechanism.ApplicationColumn);
        Assert.Equal("Name", mechanism.AccountKey);
        Assert.Empty(mechanism.Operations);
        Assert.False(await db.ConnectorOperationConfigurations.AnyAsync(operation => operation.ConnectorId == connector.Id));
        var binding = Assert.Single(await db.BusinessApplicationConnectors
            .Include(link => link.BusinessApplication).Where(link => link.ConnectorId == connector.Id
                && link.BusinessApplication!.Code == "802-Empleado Digital Bancor").ToArrayAsync());
        Assert.Equal("802-Empleado Digital Bancor", binding.BusinessApplication!.Code);
        Assert.Equal("802", binding.ExternalApplicationIdentifier);
        await AssertMainAndSoftwareSecurityAccountsAsync(fixture);
        Assert.Equal(15, await db.BusinessApplicationConnectors.CountAsync(x => x.ConnectorId == connector.Id));
        Assert.Equal(31, await db.TechnicalAccessResources.CountAsync(resource => resource.TechnicalConnectionId == connection.Id));
    }

    private static async Task AssertMainAndSoftwareSecurityAccountsAsync(TestFixture fixture)
    {
        var db = fixture.Db;
        db.ChangeTracker.Clear();
        Assert.Equal(194, await db.Persons.CountAsync());
        Assert.False(await db.Persons.IgnoreQueryFilters().AnyAsync(x => x.EmployeeNumber == "AUTH-MATRIX-EXTERNAL-001"));
        Assert.False(await db.SysUsers.IgnoreQueryFilters().AnyAsync(x => x.Username == "certificador.externo.demo"));
        var mains = await db.Accounts.AsNoTracking().Where(x => x.IsMainAccount)
            .Include(x => x.TechnicalPlatform).Include(x => x.Person).ToArrayAsync();
        Assert.Equal(194, mains.Length);
        Assert.Equal(194, mains.Select(x => x.PersonId).Distinct().Count());
        Assert.All(mains, x => Assert.Equal("PLAT_WINDOWS_AD", x.TechnicalPlatform!.Code));
        Assert.Equal(5, mains.Count(x => x.Person!.EmploymentStatus == "Terminated"));
        var mainByPerson = mains.ToDictionary(x => x.PersonId!.Value);
        var links = await db.AccountTechnicalConnections.AsNoTracking()
            .Include(x => x.Account).Include(x => x.Connector)
            .Where(x => x.Connector!.Code == "SQL_SW_SECURITY").ToArrayAsync();
        Assert.Equal(178, links.Length);
        Assert.Equal(178, links.Select(x => x.AccountId).Distinct().Count());
        Assert.Equal(178, links.Select(x => x.Account!.Username).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(links, link =>
        {
            var account = link.Account!;
            var main = mainByPerson[account.PersonId!.Value];
            Assert.Equal(main.Username, account.Username);
            Assert.EndsWith("_pr1", account.Username, StringComparison.Ordinal);
            Assert.False(account.IsMainAccount);
            Assert.Null(account.Domain);
            Assert.Equal("Named", account.AccountType);
            Assert.Equal("Active", account.Status);
            Assert.Equal("Manual SATAxis", account.Source);
            Assert.Null(account.CreatedOnPlatformAt);
            Assert.Null(account.LastLoginAt);
            Assert.Equal(link.Connector!.TechnicalConnectionId, link.TechnicalConnectionId);
            Assert.Equal(AccountTechnicalConnectionResolutionStatuses.PendingResolution, link.ResolutionStatus);
            Assert.Null(link.ExternalAccountId);
            Assert.Null(link.ObservedAccountName);
            Assert.Null(link.LastReconciledAt);
        });
        Assert.Equal(new Guid("3537c037-ce08-4d9f-985e-3e64d213c417"),
            Assert.Single(links, x => x.Account!.Username == "macosta_pr1").Account!.PublicId);
        Assert.Equal(32, links.Count(x => char.IsDigit(x.Account!.Username[^5])));
        var accountIds = links.Select(x => x.AccountId).ToArray();
        Assert.False(await db.AccountTechnicalPermissionAssignments.AnyAsync(x => accountIds.Contains(x.AccountId)));
        Assert.False(await db.AccountTechnicalRoleAssignments.AnyAsync(x => accountIds.Contains(x.AccountId)));
        var linkIds = links.Select(x => x.Id).ToArray();
        var recipients = await db.ApplicationConnectorAccountRecipients.AsNoTracking()
            .Include(x => x.BusinessApplicationConnector).ThenInclude(x => x!.BusinessApplication)
            .Where(x => linkIds.Contains(x.AccountTechnicalConnectionId)).ToArrayAsync();
        Assert.Equal(850, recipients.Length);
        Assert.Equal(178, recipients.Select(x => x.AccountTechnicalConnectionId).Distinct().Count());
        var employeeRecipients = recipients.Where(x =>
            x.BusinessApplicationConnector!.BusinessApplication!.Code == "802-Empleado Digital Bancor").ToArray();
        Assert.Equal(178, employeeRecipients.Length);
        Assert.All(employeeRecipients, x => Assert.Equal("802", x.BusinessApplicationConnector!.ExternalApplicationIdentifier));
        var personByLink = links.ToDictionary(x => x.Id, x => x.Account!.PersonId);
        Assert.All(recipients, recipient =>
        {
            Assert.Equal(personByLink[recipient.AccountTechnicalConnectionId], recipient.PersonId);
            Assert.Equal("Active", recipient.Status);
        });
        if (db.Database.IsSqlServer())
            await AssertAccountsHaveOnlyExpectedRecipientsAsync(fixture);
    }
}
