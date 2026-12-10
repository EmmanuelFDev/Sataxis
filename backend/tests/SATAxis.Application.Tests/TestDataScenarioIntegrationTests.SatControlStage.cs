using SATAxis.Application.TestData.Sets.Default;
using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SatControlStageCatalogLoadsRemovesReloadsAndPreservesUnrelatedHistoryOnSqlServer()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var emptyDatabaseName = prefix + Guid.NewGuid().ToString("N");
        var profilePath = Path.Combine(Path.GetTempPath(), $"satcs-{Guid.NewGuid():N}.protected");
        static DbContextOptions<SataxisDbContext> SqlOptions(string name) => new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(new SqlConnectionStringBuilder
            {
                DataSource = "localhost", InitialCatalog = name,
                IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
            }.ConnectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        var options = SqlOptions(databaseName);
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            var unrelated = new BusinessApplication { Code = "APLICACION_AJENA_SATCS", Name = "Aplicación ajena al escenario" };
            fixture.Db.BusinessApplications.Add(unrelated);
            await fixture.Db.SaveChangesAsync();
            var history = new AuditLog
            {
                Action = "Prueba de conservación", TargetEntityType = nameof(BusinessApplication),
                TargetEntityPublicId = unrelated.PublicId, NewValuesJson = "{\"origen\":\"ajeno\"}"
            };
            fixture.Db.AuditLogs.Add(history);
            await fixture.Db.SaveChangesAsync();

            var loaded = await fixture.TestData.LoadAsync("Cargar catálogo SATCS en SQL aislado");
            fixture.Db.ChangeTracker.Clear();
            Assert.Equal(27, loaded.BusinessApplications);
            Assert.Equal(TestDataScenarioPolicy.TechnicalPlatformCount, loaded.TechnicalPlatforms);
            Assert.Equal(TestDataScenarioPolicy.PersonCount, loaded.People);
            await AssertFormalOrganizationAsync(fixture.Db);
            var mechanism = await AssertSatControlStageCatalogAsync(fixture.Db);
            await AssertSatControlStageCommandsOnIsolatedTableAsync(fixture.Db, mechanism);
            var counts = await ScenarioCounts.ReadAsync(fixture.Db);
            await fixture.TestData.LoadAsync("Repetir la carga sin duplicar SATCS");
            fixture.Db.ChangeTracker.Clear();
            Assert.Equal(counts, await ScenarioCounts.ReadAsync(fixture.Db));

            var connection = await fixture.Db.TechnicalConnections.SingleAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE_CONNECTION");
            var firstConnectionId = connection.Id;
            var protector = new ConfigurationSecretProtector(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva"
                }).Build());
            const string fakeSecret = "secreto-ficticio-satcs-no-valido-en-ningun-servidor";
            await ExplicitGovernanceTestPolicies.ImmediateAsync(fixture.Db, nameof(TechnicalConnection));
            var console = new TechnicalConnectionConsoleApplicationService(fixture.Db, protector, PartialUpdateSqlFixture.Audit(fixture.Db));
            Assert.Equal(UseCaseHttpStatus.Ok, (await console.ReplaceCredentialsAsync(connection.PublicId,
                new ReplaceTechnicalConnectionCredentialsRequest
                {
                    RowVersion = connection.RowVersion, Values = new() { ["password"] = fakeSecret }
                })).Status);

            await fixture.TestData.RemoveAsync("Retirar SATCS y conservar la credencial protegida");
            fixture.Db.ChangeTracker.Clear();
            await AssertSatControlStageRemovedAsync(fixture.Db);
            var saved = await fixture.Db.SystemParameters.SingleAsync(x => x.Key == "TestDataSatControlStageConnectionProtected");
            Assert.True(saved.IsSensitive);
            Assert.False(saved.IsEditable);
            Assert.True(protector.IsProtected(saved.Value));
            Assert.DoesNotContain(fakeSecret, saved.Value, StringComparison.Ordinal);
            Assert.Equal("{\"origen\":\"ajeno\"}", (await fixture.Db.AuditLogs.SingleAsync(x => x.Id == history.Id)).NewValuesJson);
            Assert.True(await fixture.Db.BusinessApplications.AnyAsync(x => x.Id == unrelated.Id));

            await fixture.TestData.LoadAsync("Recargar SATCS con sus mismos identificadores públicos");
            fixture.Db.ChangeTracker.Clear();
            await AssertSatControlStageCatalogAsync(fixture.Db);
            await AssertFormalOrganizationAsync(fixture.Db);
            var restoredConnection = await fixture.Db.TechnicalConnections.SingleAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE_CONNECTION");
            Assert.NotEqual(firstConnectionId, restoredConnection.Id);
            var restoredSecret = await fixture.Db.TechnicalConnectionParameters.SingleAsync(x => x.TechnicalConnectionId == restoredConnection.Id && x.Key == "password");
            Assert.True(restoredSecret.IsSensitive);
            Assert.Equal(fakeSecret, protector.Unprotect(restoredSecret.Value));
            var reloadedCounts = await ScenarioCounts.ReadAsync(fixture.Db);
            await fixture.TestData.LoadAsync("Repetir la recarga de SATCS");
            fixture.Db.ChangeTracker.Clear();
            Assert.Equal(reloadedCounts, await ScenarioCounts.ReadAsync(fixture.Db));
            await fixture.TestData.RemoveAsync("Segundo retiro de SATCS");
            fixture.Db.ChangeTracker.Clear();
            await AssertSatControlStageRemovedAsync(fixture.Db);
            Assert.True(await fixture.Db.BusinessApplications.AnyAsync(x => x.Id == unrelated.Id));
            Assert.True(await fixture.Db.AuditLogs.AnyAsync(x => x.Id == history.Id));

            // El parámetro conservado en SATAxis no sobrevive a una limpieza de la base.
            // Una instalación nueva debe recuperar SATCS desde su propio archivo protegido.
            saved = await fixture.Db.SystemParameters.SingleAsync(x => x.Key == "TestDataSatControlStageConnectionProtected");
            await File.WriteAllTextAsync(profilePath, saved.Value);
            await using var emptyFixture = await TestFixture.CreateAsync(
                databaseOptions: SqlOptions(emptyDatabaseName), satControlStageProfilePath: profilePath);
            Assert.False(await emptyFixture.Db.SystemParameters.AnyAsync(x => x.Key == "TestDataSatControlStageConnectionProtected"));
            await emptyFixture.TestData.LoadAsync("Recuperar SATCS en una base nueva mediante el perfil protegido");
            emptyFixture.Db.ChangeTracker.Clear();
            await AssertSatControlStageCatalogAsync(emptyFixture.Db);
            var fromProfile = await emptyFixture.Db.TechnicalConnections.SingleAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE_CONNECTION");
            var profileSecret = await emptyFixture.Db.TechnicalConnectionParameters.SingleAsync(x => x.TechnicalConnectionId == fromProfile.Id && x.Key == "password");
            Assert.True(profileSecret.IsSensitive);
            Assert.Equal("Secret", profileSecret.ValueType);
            Assert.True(protector.IsProtected(profileSecret.Value));
            Assert.Equal(fakeSecret, protector.Unprotect(profileSecret.Value));
            Assert.DoesNotContain("password", fromProfile.ConfigurationJson, StringComparison.OrdinalIgnoreCase);

            // Las comillas que realmente forman parte de un secreto se conservan;
            // no se debe serializar dos veces ni recortar arbitrariamente el valor.
            const string rotatedSecret = "\"secreto-ficticio-satcs-con-comillas\"";
            await ExplicitGovernanceTestPolicies.ImmediateAsync(emptyFixture.Db, nameof(TechnicalConnection));
            var emptyConsole = new TechnicalConnectionConsoleApplicationService(emptyFixture.Db, protector, PartialUpdateSqlFixture.Audit(emptyFixture.Db));
            Assert.Equal(UseCaseHttpStatus.Ok, (await emptyConsole.ReplaceCredentialsAsync(fromProfile.PublicId,
                new ReplaceTechnicalConnectionCredentialsRequest
                {
                    RowVersion = fromProfile.RowVersion, Values = new() { ["password"] = rotatedSecret }
                })).Status);
            await emptyFixture.TestData.RemoveAsync("Actualizar el perfil externo con la credencial cambiada");
            emptyFixture.Db.ChangeTracker.Clear();
            await AssertSatControlStageRemovedAsync(emptyFixture.Db);
            var exported = await File.ReadAllTextAsync(profilePath);
            Assert.True(protector.IsProtected(exported));
            Assert.DoesNotContain(fakeSecret, exported, StringComparison.Ordinal);
            Assert.DoesNotContain(rotatedSecret, exported, StringComparison.Ordinal);
            using (var snapshot = JsonDocument.Parse(protector.Unprotect(exported)))
            {
                var password = snapshot.RootElement.GetProperty("Parameters").EnumerateArray()
                    .Single(x => x.GetProperty("Key").GetString() == "password");
                Assert.True(password.GetProperty("IsSensitive").GetBoolean());
                Assert.Equal(rotatedSecret, protector.Unprotect(password.GetProperty("Value").GetString()));
            }

            // Retirar sólo el respaldo interno de esta base temporal fuerza la lectura
            // del archivo actualizado, sin acceder a perfiles locales reales.
            var savedInEmptyDatabase = await emptyFixture.Db.SystemParameters.SingleAsync(x => x.Key == "TestDataSatControlStageConnectionProtected");
            emptyFixture.Db.SystemParameters.Remove(savedInEmptyDatabase);
            await emptyFixture.Db.SaveChangesAsync();
            await emptyFixture.TestData.LoadAsync("Recargar SATCS desde el perfil externo actualizado");
            emptyFixture.Db.ChangeTracker.Clear();
            var rotated = await emptyFixture.Db.TechnicalConnectionParameters.SingleAsync(
                x => x.TechnicalConnection!.Code == "SQL_SAT_CONTROL_STAGE_CONNECTION" && x.Key == "password");
            Assert.Equal(rotatedSecret, protector.Unprotect(rotated.Value));
            var fromProfileCounts = await ScenarioCounts.ReadAsync(emptyFixture.Db);
            await emptyFixture.TestData.LoadAsync("Repetir la carga desde el perfil sin duplicar cuentas ni credenciales");
            emptyFixture.Db.ChangeTracker.Clear();
            Assert.Equal(fromProfileCounts, await ScenarioCounts.ReadAsync(emptyFixture.Db));
        }
        finally
        {
            File.Delete(profilePath);
            foreach (var name in new[] { databaseName, emptyDatabaseName })
            {
                if (!name.StartsWith(prefix, StringComparison.Ordinal)
                    || !Guid.TryParseExact(name[prefix.Length..], "N", out _))
                    throw new InvalidOperationException("La limpieza sólo admite las bases temporales de esta prueba.");
                await using var cleanup = new SataxisDbContext(SqlOptions(name));
                await cleanup.Database.EnsureDeletedAsync();
            }
        }
    }

    [Theory]
    [InlineData("SQL_SAT_CONTROL_STAGE_CONNECTION", "SATCS_PR1", false)]
    [InlineData("SQL_SAT_CONTROL_STAGE_CONNECTION", "SATCS_PR1", true)]
    [InlineData("SATAXIS-TEST-CONN-COMM-SQL-CONNECTION", "BancoFederalGestionComercial_PR1", false)]
    [InlineData("SATAXIS-TEST-CONN-COMM-SQL-CONNECTION", "BancoFederalGestionComercial_PR1", true)]
    public async Task SqlCatalogsUseCodeDestinationsAndKeepProtectedCredentialsWithoutExternalAccess(
        string connectionCode, string expectedDatabase, bool useDatabaseProfile)
    {
        // InMemory comprueba sólo lectura del perfil y composición del catálogo;
        // las relaciones y el ciclo de retiro se prueban en SQL Server arriba.
        var isSatControlStage = connectionCode == "SQL_SAT_CONTROL_STAGE_CONNECTION";
        var profilePath = Path.Combine(Path.GetTempPath(), $"sql-test-{Guid.NewGuid():N}.protected");
        var protector = new ConfigurationSecretProtector(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva"
            }).Build());
        const string fakeSecret = "credencial-ficticia-del-perfil-sql";
        var saved = JsonSerializer.Serialize(new
        {
            // Gestión Comercial usa TestData en InMemory; el ciclo SQL comprueba el tipo real.
            Type = isSatControlStage ? "SqlServer" : "TestData",
            ConfigurationJson = JsonSerializer.Serialize(new
            {
                SQLSERVER = "perfil-sql.invalid", SQLDATABASE = "BD_FICTICIA",
                sqlIntegratedSecurity = false, username = "usuario-ficticio", sqlEncrypt = true
            }),
            Parameters = new[]
            {
                new { Key = "password", Value = protector.Protect(fakeSecret), IsSensitive = true, ValueType = "Secret", Description = "Secreto ficticio." },
                new { Key = "SQLSERVER", Value = "parametro-sql.invalid", IsSensitive = false, ValueType = "String", Description = "Servidor anterior." },
                new { Key = "SqlDatabase", Value = "BD_PARAMETRO_FICTICIA", IsSensitive = false, ValueType = "String", Description = "Base anterior." }
            }
        });
        try
        {
            await File.WriteAllTextAsync(profilePath, protector.Protect(saved));
            await using var fixture = await TestFixture.CreateAsync(
                sqlProfilePath: isSatControlStage ? null : profilePath,
                satControlStageProfilePath: isSatControlStage ? profilePath : null);
            if (useDatabaseProfile)
            {
                fixture.Db.SystemParameters.Add(new SystemParameter
                {
                    Key = isSatControlStage ? "TestDataSatControlStageConnectionProtected" : "TestDataSqlConnectionProtected",
                    Value = protector.Protect(saved), ValueType = "Protected", IsSensitive = true, Group = "TestData"
                });
                await fixture.Db.SaveChangesAsync();
            }
            await fixture.TestData.LoadAsync("Cargar perfil SQL protegido respetando el destino definido en el set");
            fixture.Db.ChangeTracker.Clear();
            var connection = await fixture.Db.TechnicalConnections.SingleAsync(x => x.Code == connectionCode);
            using var configuration = JsonDocument.Parse(connection.ConfigurationJson);
            Assert.Equal("128.128.10.63", configuration.RootElement.GetProperty("sqlServer").GetString());
            Assert.Equal(expectedDatabase, configuration.RootElement.GetProperty("sqlDatabase").GetString());
            Assert.Equal("usuario-ficticio", configuration.RootElement.GetProperty("username").GetString());
            Assert.False(configuration.RootElement.GetProperty("sqlIntegratedSecurity").GetBoolean());
            Assert.True(configuration.RootElement.GetProperty("sqlEncrypt").GetBoolean());
            if (isSatControlStage) Assert.Equal("SQL Server - BD SATCS", connection.Name);
            Assert.DoesNotContain("password", connection.ConfigurationJson, StringComparison.OrdinalIgnoreCase);
            var secret = await fixture.Db.TechnicalConnectionParameters.SingleAsync(x => x.TechnicalConnectionId == connection.Id);
            Assert.True(secret.IsSensitive);
            Assert.Equal(fakeSecret, protector.Unprotect(secret.Value));
            var connector = await fixture.Db.Connectors.SingleAsync(x => x.TechnicalConnectionId == connection.Id);
            var source = await new SATAxis.Infrastructure.AccountDiscovery.AccountDiscoverySourceReader(fixture.Db, protector)
                .LoadAsync(connector.Id, CancellationToken.None);
            Assert.Equal("128.128.10.63", source.Configuration["sqlServer"]);
            Assert.Equal(expectedDatabase, source.Configuration["sqlDatabase"]);
            Assert.Equal(fakeSecret, source.Configuration["password"]);
            Assert.False(await fixture.Db.ConnectorRuns.AnyAsync(x => x.Connector!.TechnicalConnectionId == connection.Id));
            if (isSatControlStage)
                Assert.Equal(11, await fixture.Db.AccountTechnicalConnections.CountAsync(x => x.TechnicalConnectionId == connection.Id));
            Assert.DoesNotContain(fakeSecret, await File.ReadAllTextAsync(profilePath), StringComparison.Ordinal);
        }
        finally { File.Delete(profilePath); }
    }

    private static async Task<ConnectorAccessMechanismConfiguration> AssertSatControlStageCatalogAsync(SataxisDbContext db)
    {
        var application = await db.BusinessApplications.AsNoTracking().SingleAsync(x => x.Code == "SAT_CONTROL_STAGE");
        Assert.Equal(TestDataPublicIds.For<BusinessApplication>(application.Code), application.PublicId);
        Assert.Equal("SAT Control Stage", application.Name);
        var connector = await db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection)
            .SingleAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE");
        Assert.Equal(TestDataPublicIds.For<Connector>(connector.Code), connector.PublicId);
        var connection = connector.TechnicalConnection;
        Assert.Equal("SQL Server - BD SATCS", connection.Name);
        Assert.Equal("SqlServer", connection.Type);
        Assert.Equal(TestDataPublicIds.For<TechnicalConnection>(connection.Code), connection.PublicId);
        var platform = await db.TechnicalPlatforms.AsNoTracking().SingleAsync(x => x.Id == connection.TechnicalPlatformId);
        Assert.Equal("SQL Server", platform.Name);
        Assert.Equal("Validacion", platform.Environment);
        Assert.Equal(TestDataPublicIds.For<TechnicalPlatform>("PLAT_SQL_SERVER"), platform.PublicId);
        Assert.False(await db.TechnicalPlatforms.IgnoreQueryFilters()
            .AnyAsync(x => x.Code == "PLAT_SQL_GESTION_COMERCIAL"));
        var sqlConnections = await db.TechnicalConnections.AsNoTracking()
            .Where(x => x.TechnicalPlatformId == platform.Id).ToArrayAsync();
        Assert.Equal(3, sqlConnections.Length);
        Assert.Contains(sqlConnections, x => x.Id == connection.Id);
        var commercialConnector = await db.Connectors.AsNoTracking()
            .SingleAsync(x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL");
        Assert.NotEqual(connection.Id, commercialConnector.TechnicalConnectionId);
        Assert.Contains(sqlConnections, x => x.Id == commercialConnector.TechnicalConnectionId);
        var softwareSecurityConnector = await db.Connectors.AsNoTracking()
            .SingleAsync(x => x.Code == "SQL_SW_SECURITY");
        Assert.Contains(sqlConnections, x => x.Id == softwareSecurityConnector.TechnicalConnectionId);
        var sqlAccounts = await db.Accounts.AsNoTracking()
            .Where(x => x.TechnicalPlatformId == platform.Id).Select(x => x.Id).ToArrayAsync();
        var commercialAccountIds = await db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => x.ConnectorId == commercialConnector.Id).Select(x => x.AccountId).ToArrayAsync();
        var satControlAccountIds = await db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => x.ConnectorId == connector.Id).Select(x => x.AccountId).ToArrayAsync();
        var softwareSecurityAccountIds = await db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => x.ConnectorId == softwareSecurityConnector.Id).Select(x => x.AccountId).ToArrayAsync();
        Assert.Equal(178, softwareSecurityAccountIds.Length);
        Assert.False(await db.Accounts.AnyAsync(account => account.TechnicalPlatformId == platform.Id
            && !db.AccountTechnicalConnections.Any(link => link.AccountId == account.Id)));
        Assert.Empty(commercialAccountIds.Intersect(satControlAccountIds));
        Assert.Empty(commercialAccountIds.Intersect(softwareSecurityAccountIds));
        Assert.Empty(satControlAccountIds.Intersect(softwareSecurityAccountIds));
        Assert.Equal(commercialAccountIds.Concat(satControlAccountIds).Concat(softwareSecurityAccountIds).OrderBy(x => x).ToArray(),
            sqlAccounts.OrderBy(x => x).ToArray());
        using (var transport = JsonDocument.Parse(connection.ConfigurationJson))
        {
            Assert.Equal("128.128.10.63", transport.RootElement.GetProperty("sqlServer").GetString());
            Assert.Equal("SATCS_PR1", transport.RootElement.GetProperty("sqlDatabase").GetString());
            Assert.Equal("sa_ejemplo", transport.RootElement.GetProperty("username").GetString());
            Assert.False(transport.RootElement.GetProperty("sqlIntegratedSecurity").GetBoolean());
            Assert.False(transport.RootElement.GetProperty("sqlEncrypt").GetBoolean());
            Assert.False(transport.RootElement.TryGetProperty("password", out _));
        }
        var route = Assert.Single(await db.BusinessApplicationConnectors.AsNoTracking().Where(x => x.BusinessApplicationId == application.Id).ToArrayAsync());
        Assert.Equal(connector.Id, route.ConnectorId);
        var configuration = JsonSerializer.Deserialize<PutConnectorConfigurationRequest>(connector.OperationalConfigurationJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Null(ConnectorAccountConfigurationValidator.Validate(connection.Type, configuration));
        Assert.Equal("SqlTable", configuration.AccountSource);
        Assert.Equal("dbo", configuration.AccountTableSchema);
        Assert.Equal("SatUsr", configuration.AccountTable);
        Assert.Equal("SatUsr_ID", configuration.AccountIdColumn);
        Assert.Equal("SatUsr_LogNT", configuration.AccountNameColumn);
        Assert.Empty(configuration.AccessQuery);
        Assert.Empty(configuration.ScopedAccessQuery);
        Assert.DoesNotContain("SatUsr_Activo", connector.OperationalConfigurationJson, StringComparison.OrdinalIgnoreCase);
        var mechanism = Assert.Single(configuration.Mechanisms);
        Assert.Equal("ExternalId", mechanism.AccountKey);
        Assert.Equal("SeguridadRol_ID", mechanism.AccessColumn);
        Assert.Empty(mechanism.StatusColumn);
        Assert.Equal(5, mechanism.Operations.Count);
        var expected = new[]
        {
            ("SATCS_SOPORTE_TECNICO", "SATCS - Soporte Técnico", "Medium"),
            ("SATCS_AUDITOR", "SATCS - Auditor", "Medium"),
            ("SATCS_ADMINISTRADOR", "SATCS - Administrador", "Critical"),
            ("SATCS_SUBADMINISTRADOR", "SATCS - Subadministrador", "High"),
            ("SATCS_USUARIO_NORMAL", "SATCS - Usuario Normal", "Low")
        };
        var permissions = await db.TechnicalPermissions.AsNoTracking().Include(x => x.TechnicalAccessResource)
            .Where(x => x.BusinessApplicationId == application.Id).ToArrayAsync();
        Assert.Equal(5, permissions.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            var (code, name, criticality) = expected[index];
            var permission = Assert.Single(permissions, x => x.Code == code);
            Assert.Equal(name, permission.Name);
            Assert.Equal(criticality, permission.Criticality);
            Assert.Equal(TestDataPublicIds.For<TechnicalPermission>(application.Code, code), permission.PublicId);
            Assert.Equal(connector.Id, permission.ConnectorId);
            Assert.Equal(mechanism.Id, permission.AccessMechanismId);
            Assert.Equal("SqlEntitlementTable", permission.Action);
            var resource = permission.TechnicalAccessResource!;
            Assert.Null(resource.BusinessApplicationId);
            Assert.Equal(connection.Id, resource.TechnicalConnectionId);
            Assert.Equal("RES_" + code, resource.Code);
            Assert.Equal(TestDataPublicIds.For<TechnicalAccessResource>(connection.Code, resource.Code), resource.PublicId);
            Assert.Equal((index + 1).ToString(), resource.ExternalReference);
            Assert.Equal("SqlEntitlementTable", resource.ExternalReferenceType);
            Assert.True(string.IsNullOrEmpty(resource.ExternalScope));
            var operations = await db.TechnicalPermissionOperations.AsNoTracking().Where(x => x.TechnicalPermissionId == permission.Id).ToArrayAsync();
            Assert.Equal(5, operations.Length);
            foreach (var operation in operations)
            {
                var effective = ConnectorOperationConfigurationService.Resolve(connector, null, operation, permission.AccessMechanismId);
                var unavailable = operation.OperationType == "Rollback";
                Assert.Equal(unavailable ? "Unavailable" : "Automatic", effective.ExecutionMode);
                Assert.Equal(0, effective.MaxRetries);
                if (!unavailable) Assert.False(string.IsNullOrWhiteSpace(effective.CommandTemplate));
            }
        }
        var permissionIds = permissions.Select(x => x.Id).ToArray();
        Assert.False(await db.TechnicalRoles.AnyAsync(x => x.BusinessApplicationId == application.Id));
        await AssertSatControlStageAccountsAsync(db, platform, connection, connector, route, permissions);
        Assert.False(await db.AccountTechnicalPermissionAssignments.AnyAsync(x => permissionIds.Contains(x.TechnicalPermissionId)));
        Assert.Equal(11, await db.LaborRoleTechnicalPermissionRequirements.CountAsync(x => permissionIds.Contains(x.TechnicalPermissionId)));
        Assert.False(await db.ConnectorRuns.AnyAsync(x => x.ConnectorId == connector.Id));
        return mechanism;
    }

    private static async Task AssertSatControlStageRemovedAsync(SataxisDbContext db)
    {
        Assert.False(await db.BusinessApplications.IgnoreQueryFilters().AnyAsync(x => x.Code == "SAT_CONTROL_STAGE"));
        Assert.False(await db.TechnicalPlatforms.IgnoreQueryFilters().AnyAsync(x => x.Code == "PLAT_SQL_SERVER"));
        Assert.False(await db.Connectors.IgnoreQueryFilters().AnyAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE"));
        Assert.False(await db.TechnicalConnections.IgnoreQueryFilters().AnyAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE_CONNECTION"));
        Assert.False(await db.TechnicalPermissions.IgnoreQueryFilters().AnyAsync(x => x.Code.StartsWith("SATCS_")));
        Assert.False(await db.TechnicalAccessResources.IgnoreQueryFilters().AnyAsync(x => x.Code.StartsWith("RES_SATCS_")));
        Assert.Empty(await db.TechnicalConnectionParameters.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.Positions.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.LaborRoles.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.PositionLaborRoles.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.AccountTechnicalConnections.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().ToArrayAsync());
    }

    private static async Task AssertSatControlStageCommandsOnIsolatedTableAsync(SataxisDbContext db, ConnectorAccessMechanismConfiguration mechanism)
    {
        // Esta tabla existe sólo en la base temporal con GUID del fixture.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.SatUsr (SatUsr_ID smallint NOT NULL PRIMARY KEY, SatUsr_LogNT varchar(100) NOT NULL,
                SeguridadRol_ID smallint NULL, SatUsr_Activo bit NOT NULL);
            INSERT INTO dbo.SatUsr VALUES (100,'nova\demo',1,0),(101,'nova\otra',2,1);
            """);
        await using var sql = new SqlConnection(db.Database.GetConnectionString());
        await sql.OpenAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection)
            .SingleAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE");
        var applicationId = await db.BusinessApplications.Where(x => x.Code == "SAT_CONTROL_STAGE")
            .Select(x => x.Id).SingleAsync();
        var identification = ConnectorAccountIdentification.From(connector, applicationId);
        await using var lookup = sql.CreateCommand();
        lookup.CommandText = identification.LookupByNameCommandTemplate;
        lookup.Parameters.Add("@UserName", SqlDbType.NVarChar, 256).Value = @"nova\demo";
        Assert.Equal("100", await lookup.ExecuteScalarAsync());
        lookup.Parameters["@UserName"].Value = "demo";
        Assert.Null(await lookup.ExecuteScalarAsync());
        // Un literal de dominio es válido en T-SQL. No se agrega al comando real:
        // la Cuenta del escenario ya contiene el nombre completo.
        lookup.CommandText = @"SELECT CONVERT(nvarchar(max), SatUsr_ID) FROM dbo.SatUsr WHERE SatUsr_LogNT = N'nova\' + @UserName;";
        Assert.Equal("100", await lookup.ExecuteScalarAsync());
        await using var operation = sql.CreateCommand();
        operation.Parameters.Add("@ExternalAccountId", SqlDbType.NVarChar, 512).Value = "100";
        operation.Parameters.Add("@ResourceExternalReference", SqlDbType.NVarChar, 512);
        await using var state = sql.CreateCommand();
        state.CommandText = "SELECT SeguridadRol_ID FROM dbo.SatUsr WHERE SatUsr_ID=100;";
        await using var reset = sql.CreateCommand();
        reset.CommandText = "UPDATE dbo.SatUsr SET SeguridadRol_ID=@Role WHERE SatUsr_ID=100;";
        reset.Parameters.Add("@Role", SqlDbType.SmallInt);
        string Command(string kind) => mechanism.Operations.Single(x => x.OperationType == kind).CommandTemplate!;
        for (var currentRole = 1; currentRole <= 5; currentRole++)
        for (var targetRole = 1; targetRole <= 5; targetRole++)
        {
            reset.Parameters["@Role"].Value = currentRole;
            await reset.ExecuteNonQueryAsync();
            operation.Parameters["@ResourceExternalReference"].Value = targetRole.ToString();
            operation.CommandText = Command("Query");
            Assert.Equal(currentRole == targetRole, (bool)(await operation.ExecuteScalarAsync())!);
            operation.CommandText = Command("Grant");
            Assert.Equal(1, await operation.ExecuteNonQueryAsync());
            Assert.Equal(targetRole, Convert.ToInt32(await state.ExecuteScalarAsync()));
            operation.CommandText = Command("Verify");
            Assert.True((bool)(await operation.ExecuteScalarAsync())!);
            await reset.ExecuteNonQueryAsync();
            operation.CommandText = Command("Revoke");
            await operation.ExecuteNonQueryAsync();
            Assert.Equal(currentRole == targetRole ? 5 : currentRole, Convert.ToInt32(await state.ExecuteScalarAsync()));
        }
        operation.Parameters["@ExternalAccountId"].Value = "102";
        operation.CommandText = Command("Query");
        Assert.Null(await operation.ExecuteScalarAsync());
        state.CommandText = "SELECT COUNT(*) FROM dbo.SatUsr WHERE (SatUsr_ID=100 AND SatUsr_LogNT='nova\\demo' AND SatUsr_Activo=0) OR (SatUsr_ID=101 AND SatUsr_LogNT='nova\\otra' AND SeguridadRol_ID=2 AND SatUsr_Activo=1);";
        Assert.Equal(2, Convert.ToInt32(await state.ExecuteScalarAsync()));
    }
}
