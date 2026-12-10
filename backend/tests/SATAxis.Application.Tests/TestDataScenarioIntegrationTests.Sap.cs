using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task SapDefinitionsAndProtectedCredentialSurviveBothSetsRemovalReloadSql()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer($"Server=localhost;Database=SATAxisDemoOriginTest_{Guid.NewGuid():N};Integrated Security=True;Encrypt=False",
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        await using var fixture = await TestFixture.CreateAsync(databaseOptions: options, includeDemo: true);
        var db = fixture.Db;
        var protector = SoftwareSecurityTestProtector();
        const string secret = "credencial-ficticia-sap-sin-acceso-externo";
        var originalIds = new Dictionary<string, Guid>();
        var unrelated = new TechnicalPlatform { Code = "PLAT_SAP_AJENA", Name = "SAP ajeno al escenario", Type = "Directory" };
        db.TechnicalPlatforms.Add(unrelated);
        await db.SaveChangesAsync();
        var unrelatedId = unrelated.PublicId;

        // Carga, retiro y recarga de ambos sets sobre SQL real, sin invocar SAP.
        foreach (var set in new[] { "default", "Demo", "default", "Demo" })
        {
            var loaded = await fixture.TestData.LoadAsync("Probar SAP en ambos sets aislados", setIdentifier: set);
            db.ChangeTracker.Clear();
            Assert.Equal(1, loaded.ScenarioRevision);
            Assert.Equal(3, loaded.TechnicalPlatforms);
            var connection = await db.TechnicalConnections.Include(row => row.TechnicalPlatform)
                .SingleAsync(row => row.Code == "SAP");
            var connector = await db.Connectors.SingleAsync(row => row.Code == "SAP");
            Assert.Equal(connection.Id, connector.TechnicalConnectionId);
            Assert.Equal("PLAT_SAP", connection.TechnicalPlatform!.Code);
            Assert.Equal("SAP", connection.Name);
            Assert.Equal(TechnicalConnectionTypes.SapRoles, connection.Type);
            Assert.False(connector.ReadOnlyMode);
            Assert.True(connector.SupportsRemediation);
            Assert.Equal(4, await db.Accounts.CountAsync(row => row.TechnicalPlatformId == connection.TechnicalPlatformId));
            Assert.False(await db.TechnicalRoles.AnyAsync(row => row.ConnectorId == connector.Id));
            Assert.Equal(4, await db.TechnicalPermissions.CountAsync(row => row.ConnectorId == connector.Id));
            Assert.False(await db.ConnectorOperationConfigurations.AnyAsync(row => row.ConnectorId == connector.Id));
            Assert.False(await db.ConnectorRuns.AnyAsync(row => row.ConnectorId == connector.Id));
            using (var configuration = JsonDocument.Parse(connection.ConfigurationJson))
                Assert.Empty(SapRoleConnectionConfiguration.Validate(configuration.RootElement));
            Assert.DoesNotContain(secret, connection.ConfigurationJson, StringComparison.Ordinal);
            var firstLoad = !originalIds.ContainsKey(set);
            if (originalIds.TryGetValue(set, out var expectedId))
                Assert.Equal(expectedId, connection.PublicId);
            else
                originalIds[set] = connection.PublicId;
            Assert.Equal(loaded.TotalRecords,
                (await fixture.TestData.LoadAsync("Repetir sin duplicados", setIdentifier: set)).TotalRecords);

            // La restauración idempotente limpia el seguimiento. Editar instancias
            // releídas para que el perfil y los IDs que siguen sí queden guardados.
            connection = await db.TechnicalConnections.Include(row => row.TechnicalPlatform)
                .SingleAsync(row => row.Code == "SAP");
            connector = await db.Connectors.SingleAsync(row => row.Code == "SAP");
            var password = await db.TechnicalConnectionParameters.SingleOrDefaultAsync(row =>
                row.TechnicalConnectionId == connection.Id && row.Key == "password");
            if (password is null)
            {
                Assert.Single(originalIds);
                db.TechnicalConnectionParameters.Add(new TechnicalConnectionParameter
                {
                    TechnicalConnectionId = connection.Id, Key = "password", Value = protector.Protect(secret),
                    IsSensitive = true, ValueType = "Secret", Description = "Credencial ficticia de prueba"
                });
            }
            else
            {
                Assert.True(password.IsSensitive);
                Assert.True(protector.IsProtected(password.Value));
                Assert.Equal(secret, protector.Unprotect(password.Value));
                using var restored = JsonDocument.Parse(connection.ConfigurationJson);
                Assert.Equal(set == "Demo" ? "LoadBalanced" : "Direct",
                    restored.RootElement.GetProperty("sapConnectionMode").GetString());
                if (set == "Demo") Assert.False(restored.RootElement.TryGetProperty("host", out _));
                else Assert.False(restored.RootElement.TryGetProperty("sapMessageServer", out _));
            }
            if (firstLoad)
            {
                // Reproduce los tres registros locales incorporados al escenario:
                // sus identidades conocidas todavía no están en el manifiesto.
                var manifestKey = set == "default" ? "DemoDataManifest" : "TestData.Demo.Manifest";
                var manifestParameter = await db.SystemParameters.SingleAsync(row => row.Key == manifestKey);
                var manifest = JsonNode.Parse(manifestParameter.Value)!.AsObject();
                foreach (var (type, id) in new[]
                {
                    (nameof(TechnicalPlatform), connection.TechnicalPlatformId),
                    (nameof(TechnicalConnection), connection.Id),
                    (nameof(Connector), connector.Id)
                })
                {
                    var ids = manifest["Entities"]![type]!.AsArray();
                    ids.Remove(ids.Single(node => node!.GetValue<long>() == id));
                }
                manifestParameter.Value = manifest.ToJsonString();
                if (set == "Demo")
                {
                    connection.PublicId = new("265f913d-626e-45af-bb2e-cc84966e38d2");
                    connection.TechnicalPlatform!.PublicId = new("65610b3c-8ba5-4d6f-81c5-d88e8ce7c3cc");
                    connector.PublicId = new("a931f816-7e4a-44f9-ae08-ef85f6641004");
                }
            }
            // Alternar los modos comprueba que el perfil compartido no mezcla destinos.
            connection.ConfigurationJson = set == "default"
                ? JsonSerializer.Serialize(new { sapConnectionMode = "LoadBalanced", sapMessageServer = "sap.invalid",
                    sapSystemId = "R01", sapLogonGroup = "PUBLIC", client = "000", language = "ES",
                    username = "SVC_SATAXIS", credentialSource = "Manual" })
                : JsonSerializer.Serialize(new { sapConnectionMode = "Direct", host = "sap.invalid",
                    systemNumber = "00", client = "000", language = "ES",
                    username = "SVC_SATAXIS", credentialSource = "Manual" });
            await db.SaveChangesAsync();
            await fixture.TestData.RemoveAsync("Retirar sólo el escenario", setIdentifier: set);
            db.ChangeTracker.Clear();
            Assert.False(await db.Connectors.IgnoreQueryFilters().AnyAsync(row => row.Code == "SAP"));
            Assert.False(await db.TechnicalConnections.IgnoreQueryFilters().AnyAsync(row => row.Code == "SAP"));
            Assert.False(await db.TechnicalPlatforms.IgnoreQueryFilters().AnyAsync(row => row.Code == "PLAT_SAP"));
            Assert.True(await db.TechnicalPlatforms.AnyAsync(row => row.PublicId == unrelatedId));
            var saved = await db.SystemParameters.SingleAsync(row => row.Key == "TestDataSapConnectionProtected");
            Assert.True(saved.IsSensitive);
            Assert.True(protector.IsProtected(saved.Value));
            Assert.DoesNotContain(secret, saved.Value, StringComparison.Ordinal);
        }
        Assert.NotEqual(originalIds["default"], originalIds["Demo"]);
    }

    [Theory]
    [InlineData("default", "Direct")]
    [InlineData("Demo", "Direct")]
    [InlineData("default", "LoadBalanced")]
    [InlineData("Demo", "LoadBalanced")]
    public async Task SapProtectedFileRestoresCompleteModeWithoutExternalAccess(string set, string mode)
    {
        var path = Path.Combine(Path.GetTempPath(), $"sataxis-sap-{Guid.NewGuid():N}.protected");
        var protector = SoftwareSecurityTestProtector();
        const string secret = "credencial-ficticia-del-perfil-sap";
        var configuration = mode == "Direct"
            ? JsonSerializer.Serialize(new { sapConnectionMode = mode, host = "sap.invalid", systemNumber = "01",
                client = "100", language = "ES", username = "SVC_SATAXIS", credentialSource = "Manual" })
            : JsonSerializer.Serialize(new { sapConnectionMode = mode, sapMessageServer = "sap.invalid",
                sapSystemId = "R01", sapLogonGroup = "PUBLIC", client = "100", language = "ES",
                username = "SVC_SATAXIS", credentialSource = "Manual" });
        var profile = new
        {
            Type = TechnicalConnectionTypes.SapRoles, ConfigurationJson = configuration,
            Parameters = new[] { new { Key = "password", Value = protector.Protect(secret), ValueType = "Secret",
                IsSensitive = true, Description = "Credencial ficticia" } }
        };
        try
        {
            await File.WriteAllTextAsync(path, protector.Protect(JsonSerializer.Serialize(profile)));
            // InMemory sólo comprueba composición de configuración. El ciclo relacional
            // y las FK se prueban en SapDefinitionsAndProtectedCredentialSurviveBothSetsRemovalReloadSql.
            await using var fixture = await TestFixture.CreateAsync(includeDemo: true, sapProfilePath: path);
            await fixture.TestData.LoadAsync("Perfil SAP aislado", setIdentifier: set);
            fixture.Db.ChangeTracker.Clear();
            var connection = await fixture.Db.TechnicalConnections.SingleAsync(row => row.Code == "SAP");
            Assert.Equal(configuration, connection.ConfigurationJson);
            var parameter = await fixture.Db.TechnicalConnectionParameters.SingleAsync(row =>
                row.TechnicalConnectionId == connection.Id && row.Key == "password");
            Assert.True(parameter.IsSensitive);
            Assert.Equal(secret, protector.Unprotect(parameter.Value));
        }
        finally { File.Delete(path); }
    }
}
