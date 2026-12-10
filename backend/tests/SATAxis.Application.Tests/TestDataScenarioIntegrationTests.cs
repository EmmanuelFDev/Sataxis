using SATAxis.Infrastructure.TestData.Sets.Default;
using SATAxis.Infrastructure.TestData.Sets.Shared;
using SATAxis.Application.TestData.Sets.Default;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Access;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Batch;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Lookups;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Application.TestData;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Fact]
    public async Task RemediationCreationResolvesDeviationFromItsCertificationItemForeignKey()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var item = new CertificationItem
        {
            CertificationCampaignId = 101,
            CertificationCampaignRunId = 202,
            SequenceNumber = 1,
            CanonicalAccessKey = "TEST:ACCESS",
            AccessCode = "TEST-ACCESS",
            AccessDisplayName = "Acceso de prueba"
        };
        fixture.Db.CertificationItems.Add(item);
        await fixture.Db.SaveChangesAsync();

        var deviation = new AccessDeviation
        {
            DeviationNumber = "DEV-ITEM-FK-001",
            CertificationCampaignId = item.CertificationCampaignId,
            CertificationItemId = item.Id,
            Description = "Desvío asociado mediante la FK autoritativa del ítem.",
            RecommendedAction = "Revisar el hallazgo."
        };
        fixture.Db.AccessDeviations.Add(deviation);
        await fixture.Db.SaveChangesAsync();

        var service = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService());

        var task = await service.CreateAsync(new CreateAccessRemediationRequest(
            AccessDeviationId: null,
            CertificationCampaignId: null,
            CertificationItemId: item.PublicId,
            RemediationType: string.Empty,
            RecommendedAction: string.Empty));

        Assert.Equal(deviation.Id, task.AccessDeviationId);
        Assert.Equal(item.Id, task.CertificationItemId);
        Assert.Equal(item.CertificationCampaignId, task.CertificationCampaignId);
    }

    [Fact]
    public async Task RemediationCreationResolvesCertificationOriginFromItsDeviationForeignKey()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var item = new CertificationItem
        {
            CertificationCampaignId = 303,
            CertificationCampaignRunId = 404,
            SequenceNumber = 1,
            CanonicalAccessKey = "TEST:DEVIATION:ACCESS",
            AccessCode = "TEST-DEVIATION-ACCESS",
            AccessDisplayName = "Acceso de prueba desde desvío"
        };
        var otherItem = new CertificationItem
        {
            CertificationCampaignId = 505,
            CertificationCampaignRunId = 606,
            SequenceNumber = 2,
            CanonicalAccessKey = "TEST:OTHER:ACCESS",
            AccessCode = "TEST-OTHER-ACCESS",
            AccessDisplayName = "Otro acceso de prueba"
        };
        fixture.Db.CertificationItems.AddRange(item, otherItem);
        await fixture.Db.SaveChangesAsync();

        var deviation = new AccessDeviation
        {
            DeviationNumber = "DEV-ORIGIN-FK-001",
            CertificationCampaignId = item.CertificationCampaignId,
            CertificationItemId = item.Id,
            Description = "Desvío usado como origen autoritativo de la remediación.",
            RecommendedAction = "Revisar el hallazgo."
        };
        fixture.Db.AccessDeviations.Add(deviation);
        await fixture.Db.SaveChangesAsync();

        var service = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService());

        var task = await service.CreateAsync(new CreateAccessRemediationRequest(
            AccessDeviationId: deviation.PublicId,
            CertificationCampaignId: null,
            CertificationItemId: null,
            RemediationType: string.Empty,
            RecommendedAction: string.Empty));

        Assert.Equal(deviation.Id, task.AccessDeviationId);
        Assert.Equal(item.Id, task.CertificationItemId);
        Assert.Equal(item.CertificationCampaignId, task.CertificationCampaignId);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(
            new CreateAccessRemediationRequest(
                AccessDeviationId: deviation.PublicId,
                CertificationCampaignId: null,
                CertificationItemId: otherItem.PublicId,
                RemediationType: string.Empty,
                RecommendedAction: string.Empty)));
        Assert.Contains("no coinciden en Ítem de Certificación", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PersonNotesAreOptionalAndNormalizedToEmptyText()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var service = new PersonPublicBoundaryService(fixture.Db);

        var resolution = await service.ResolveWriteAsync(new SavePersonRequest(
            EmployeeNumber: "PERSONA-SIN-NOTAS",
            FirstName: "Persona",
            LastName: "Sin notas",
            Email: "persona.sin.notas@sataxis.local",
            DocumentNumber: null,
            EmploymentType: "Employee",
            EmploymentStatus: "Active",
            HireDate: null,
            TerminationDate: null,
            CompanyId: null,
            CostCenterId: null));

        Assert.Null(resolution.Error);
        Assert.NotNull(resolution.Person);
        Assert.Equal(string.Empty, resolution.Person.Notes);
    }

    [Fact]
    public async Task LoadIsEnterpriseSizedIdempotentAndActivatable()
    {
        await using var fixture = await TestFixture.CreateAsync();

        var first = await fixture.TestData.LoadAsync("Prueba integral bancaria");

        Assert.True(first.IsLoaded);
        Assert.True(first.IsActive);
        Assert.Equal(TestDataScenarioPolicy.ScenarioRevision, first.ScenarioRevision);
        Assert.Equal(TestDataScenarioPolicy.CompanyCount, first.Companies);
        Assert.Equal(TestDataScenarioPolicy.PersonCount, first.People);
        Assert.Equal(TestDataScenarioPolicy.ApplicationCount, first.BusinessApplications);
        Assert.Equal(TestDataScenarioPolicy.TechnicalPlatformCount, first.TechnicalPlatforms);
        Assert.Equal(TestDataScenarioPolicy.CampaignCount, first.Campaigns);
        Assert.True(first.TotalRecords > 1_000);
        await AssertImportedLocalCatalogAsync(fixture);

        var technicalAccessResources = await fixture.Db.TechnicalAccessResources.ToArrayAsync();
        Assert.NotEmpty(technicalAccessResources);
        var commercialApplicationId = await fixture.Db.BusinessApplications
            .Where(application => application.Code == "SATAXIS-TEST-APP-COMM").Select(application => application.Id).SingleAsync();
        Assert.Equal(4, technicalAccessResources.Count(resource => resource.ExternalReferenceType == "SapRole"));
        Assert.All(technicalAccessResources, resource =>
        {
            if (resource.ExternalReferenceType == "SapRole") Assert.Equal(commercialApplicationId, resource.BusinessApplicationId);
            else Assert.Null(resource.BusinessApplicationId);
            Assert.True(resource.TechnicalConnectionId > 0);
        });
        Assert.DoesNotContain(
            technicalAccessResources,
            resource => resource.ExternalReference != "" && resource.ExternalReferenceType == "");
        var activeDirectoryResources = technicalAccessResources
            .Where(resource => resource.ExternalReferenceType == "SamAccountName")
            .ToArray();
        Assert.NotEmpty(activeDirectoryResources);
        Assert.All(activeDirectoryResources, resource =>
        {
            Assert.DoesNotContain("=", resource.ExternalReference, StringComparison.Ordinal);
            Assert.Null(resource.ResourcePath);
        });
        var coreResources = technicalAccessResources
            .Where(resource => resource.Code.StartsWith("SATAXIS-TEST-CORE-RES-", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(8, coreResources.Length);
        Assert.All(coreResources, resource =>
        {
            var permissionCode = resource.Code["SATAXIS-TEST-CORE-RES-".Length..];
            Assert.Equal($"GG_SATAXIS_CORE_{permissionCode}_PR1", resource.ExternalReference);
            Assert.Equal("SamAccountName", resource.ExternalReferenceType);
            Assert.Equal(TestDataPublicIds.For<TechnicalAccessResource>("SATAXIS-TEST-APP-CORE", resource.Code), resource.PublicId);
        });
        var catalogPermissions = await fixture.Db.TechnicalPermissions.AsNoTracking()
            .Select(permission => new
            {
                permission.Code,
                permission.Name,
                permission.PublicId,
                ApplicationCode = permission.BusinessApplication!.Code,
                PlatformCode = permission.Connector!.TechnicalConnection.TechnicalPlatform!.Code,
                ResourceCode = permission.TechnicalAccessResource!.Code
            }).ToArrayAsync();
        var adPermissions = catalogPermissions.Where(permission => permission.PlatformCode == "PLAT_WINDOWS_AD").ToArray();
        Assert.Equal(97, adPermissions.Length);
        Assert.All(adPermissions, permission =>
        {
            Assert.StartsWith("AD - ", permission.Code);
            Assert.StartsWith("AD - ", permission.Name);
            var initialCode = permission.Code["AD - ".Length..];
            Assert.False(initialCode.StartsWith("AD - ", StringComparison.Ordinal));
            Assert.False(permission.Name["AD - ".Length..].StartsWith("AD - ", StringComparison.Ordinal));
            Assert.False(permission.ResourceCode.StartsWith("AD - ", StringComparison.Ordinal));
            // Los nueve permisos AD importados conservan los IDs de la instalación,
            // comprobados por la prueba específica del catálogo aprobado.
            if (permission.Code is not ("AD - 715_PosicionConsolidada" or "AD - GPR_UsuariosSucursales"
                or "AD - 563_DesentralizadorPrestamos" or "AD - 582_MercadoCambio"
                or "AD - 707_CaratulasLegajosWeb" or "AD - 733_SIValores"
                or "AD - 781_TCW_Empresa" or "AD - TRNL_POROPE" or "AD - TRNN_POROPE"))
                Assert.Equal(TestDataPublicIds.For<TechnicalPermission>(permission.ApplicationCode,
                    permission.ApplicationCode == "SATAXIS-TEST-APP-CORE" ? initialCode : "PR1_" + initialCode), permission.PublicId);
        });
        var sqlPermissions = catalogPermissions.Where(permission => permission.PlatformCode == "PLAT_SQL_SERVER").ToArray();
        Assert.NotEmpty(sqlPermissions);
        Assert.All(sqlPermissions, permission =>
        {
            Assert.False(permission.Code.StartsWith("AD - ", StringComparison.Ordinal));
            Assert.False(permission.Name.StartsWith("AD - ", StringComparison.Ordinal));
        });
        var directAssignments = await fixture.Db.AccountTechnicalPermissionAssignments.AsNoTracking()
            .Select(assignment => new
            {
                assignment.PublicId,
                assignment.Account!.Username,
                PlatformCode = assignment.Account.TechnicalPlatform!.Code,
                ApplicationCode = assignment.TechnicalPermission!.BusinessApplication!.Code,
                PermissionCode = assignment.TechnicalPermission.Code
            }).ToArrayAsync();
        Assert.NotEmpty(directAssignments);
        Assert.All(directAssignments, assignment =>
        {
            var initialCode = assignment.PlatformCode == "PLAT_WINDOWS_AD"
                ? assignment.PermissionCode["AD - ".Length..]
                : assignment.PermissionCode;
            Assert.Equal(TestDataPublicIds.For<AccountTechnicalPermissionAssignment>(assignment.PlatformCode,
                assignment.Username, assignment.ApplicationCode, initialCode), assignment.PublicId);
        });
        var commercialResources = technicalAccessResources
            .Where(resource => resource.Code.StartsWith("SATAXIS-TEST-COMM-RES-", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(8, commercialResources.Length);
        Assert.All(commercialResources, resource =>
        {
            var permissionCode = resource.Code["SATAXIS-TEST-COMM-RES-".Length..];
            Assert.Equal($"SATAXIS_COMM_{permissionCode}_PR1", resource.ExternalReference);
            Assert.Equal("SqlEntitlementTable", resource.ExternalReferenceType);
            Assert.Equal(TestDataPublicIds.For<TechnicalAccessResource>("SATAXIS-TEST-APP-COMM", resource.Code), resource.PublicId);
        });

        await AssertScenarioShapeAsync(fixture);
        await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);
        await AssertDeterministicDynamicQueryFixturesAsync(fixture);
        var agileAssignmentEmployeeNumbers = fixture.Agile.Commands
            .Where(command => command.Command == AgileCommand.UpsertAssignment)
            .Select(command => command.Parameters["@employeeNumber"]?.ToString())
            .OfType<string>()
            .ToArray();
        var documentedEmployeeNumbers = Enumerable.Range(1, TestDataScenarioPolicy.ReusedDocumentedPersonCount)
            .Select(TestDataScenarioPolicy.EmployeeNumber)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(64, agileAssignmentEmployeeNumbers.Length);
        Assert.DoesNotContain(agileAssignmentEmployeeNumbers, documentedEmployeeNumbers.Contains);
        Assert.DoesNotContain(TestDataScenarioPolicy.EmployeeNumber(81), agileAssignmentEmployeeNumbers);
        var retainedAgileAssignment = fixture.Agile.Commands.Single(command =>
            command.Command == AgileCommand.UpsertAssignment
            && command.Parameters["@employeeNumber"]?.ToString() == TestDataScenarioPolicy.EmployeeNumber(53));
        Assert.Equal("Tribe", retainedAgileAssignment.Parameters["@structureType"]);
        Assert.Equal(TestDataScenarioPolicy.Prefix + "TRIBE-04", retainedAgileAssignment.Parameters["@structureCode"]);
        Assert.Equal(TestDataScenarioPolicy.Prefix + "AGILE-BUSINESS-ANALYST", retainedAgileAssignment.Parameters["@agileRoleCode"]);

        var countsBeforeSecondLoad = await ScenarioCounts.ReadAsync(fixture.Db);
        var second = await fixture.TestData.LoadAsync("Carga idempotente");
        var countsAfterSecondLoad = await ScenarioCounts.ReadAsync(fixture.Db);

        Assert.True(second.IsActive);
        Assert.Equal(countsBeforeSecondLoad, countsAfterSecondLoad);

        var inactive = await fixture.TestData.DeactivateAsync("Desactivar conservando los registros visibles");
        Assert.True(inactive.IsLoaded);
        Assert.False(inactive.IsActive);
        Assert.Equal(TestDataScenarioPolicy.GeneratedPersonCount,
            await fixture.Db.Persons.CountAsync(x => x.EmployeeNumber.StartsWith(TestDataScenarioPolicy.Prefix)));
        Assert.Equal(TestDataScenarioPolicy.BusinessProcessCount,
            await fixture.Db.BusinessProcesses.CountAsync(x => x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "BP-")));
        Assert.DoesNotContain(await fixture.Db.Persons
            .IgnoreQueryFilters()
            .Where(x => x.EmployeeNumber.StartsWith(TestDataScenarioPolicy.Prefix))
            .ToListAsync(), x => x.IsDeleted);

        var reactivated = await fixture.TestData.ActivateAsync("Reactivar los datos de prueba");
        Assert.True(reactivated.IsLoaded);
        Assert.True(reactivated.IsActive);
        Assert.Equal(TestDataScenarioPolicy.GeneratedPersonCount,
            await fixture.Db.Persons.CountAsync(x => x.EmployeeNumber.StartsWith(TestDataScenarioPolicy.Prefix)));
        Assert.Equal(TestDataScenarioPolicy.BusinessProcessCount,
            await fixture.Db.BusinessProcesses.CountAsync(x => x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "BP-")));
        Assert.Equal(TestDataScenarioPolicy.DocumentedApplicationBusinessProcessCount,
            await fixture.Db.BusinessApplicationBusinessProcesses.CountAsync());

        var reactivatedConfigurations = fixture.Agile.Commands
            .Where(command => command.Command == AgileCommand.UpsertStructureRoleConfiguration)
            .ToArray();
        Assert.NotEmpty(reactivatedConfigurations);
        Assert.All(reactivatedConfigurations, command =>
            Assert.False(string.IsNullOrWhiteSpace(command.Parameters["@technicalPermissionIds"]?.ToString())));
    }

    [Fact]
    public async Task LoadFailsWithoutCreatingAReplacementWhenDefaultCompanyIsMissing()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var company = await fixture.Db.Companies.SingleAsync(
            x => x.PublicId == DefaultCompanyDefinition.PublicId);
        company.IsDeleted = true;
        company.DeletedAt = DateTimeOffset.UtcNow;
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();
        Assert.Empty(await fixture.Db.Companies.ToListAsync());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.TestData.LoadAsync("No recrear la Empresa predeterminada"));

        Assert.Contains("No existe la Empresa predeterminada", error.Message, StringComparison.Ordinal);
        var retainedCompany = await fixture.Db.Companies.IgnoreQueryFilters().SingleAsync();
        Assert.True(retainedCompany.IsDeleted);
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task IndependentScenarioLoadsReuseAllManagedPublicIdentifiers()
    {
        await using var firstFixture = await TestFixture.CreateAsync();
        await using var secondFixture = await TestFixture.CreateAsync();

        await firstFixture.TestData.LoadAsync("Primera instalación limpia");
        await secondFixture.TestData.LoadAsync("Segunda instalación limpia");

        var first = await ReadManagedPublicIdsAsync(firstFixture.Db);
        var second = await ReadManagedPublicIdsAsync(secondFixture.Db);
        Assert.NotEmpty(first);
        Assert.Equal(first.Length, first.Distinct().Count());
        Assert.Equal(first, second);

        static Guid[] AgilePublicIds(RecordingAgileGovernanceStore store)
        {
            return store.Commands
                .Where(command => command.Parameters.TryGetValue("@publicId", out var value) && value is Guid)
                .Select(command => (Guid)command.Parameters["@publicId"]!)
                .OrderBy(value => value)
                .ToArray();
        }

        var firstAgile = AgilePublicIds(firstFixture.Agile);
        var secondAgile = AgilePublicIds(secondFixture.Agile);
        Assert.NotEmpty(firstAgile);
        Assert.Equal(firstAgile.Length, firstAgile.Distinct().Count());
        Assert.Equal(firstAgile, secondAgile);
        Assert.Equal(first.Length + firstAgile.Length, first.Concat(firstAgile).Distinct().Count());
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task ExplicitScenarioRemovalAndReloadPreserveManagedPublicIdentifiers()
    {
        await using var fixture = await TestFixture.CreateAsync();

        await fixture.TestData.LoadAsync("Carga inicial para validar recarga");
        var beforeRemoval = await ReadManagedPublicIdsAsync(fixture.Db);
        var manifestJson = await fixture.Db.SystemParameters
            .Where(parameter => parameter.Key == "DemoDataManifest")
            .Select(parameter => parameter.Value)
            .SingleAsync();
        var manifestRoot = Assert.IsType<JsonObject>(JsonNode.Parse(manifestJson));
        var manifestEntities = Assert.IsType<JsonObject>(manifestRoot["Entities"]);
        Assert.False(manifestEntities.ContainsKey(nameof(SecurityMatrix)));
        Assert.False(manifestEntities.ContainsKey(nameof(CertificationCampaign)));
        Assert.False(manifestEntities.ContainsKey(nameof(ScheduledJob)));
        Assert.False(manifestEntities.ContainsKey(nameof(ConnectorRun)));
        Assert.False(manifestEntities.ContainsKey(nameof(Company)));
        Assert.DoesNotContain(manifestEntities, entry => entry.Value?.AsArray().Count == 0);

        var removed = await fixture.TestData.RemoveAsync("Retiro controlado previo a la recarga");
        Assert.False(removed.IsLoaded);
        Assert.Equal(0, await fixture.Db.SecurityMatrices.IgnoreQueryFilters().CountAsync());
        Assert.Equal(0, await fixture.Db.SecurityMatrixVersions.IgnoreQueryFilters().CountAsync());

        await fixture.TestData.LoadAsync("Recarga explícita del mismo escenario");
        var afterReload = await ReadManagedPublicIdsAsync(fixture.Db);

        Assert.Equal(beforeRemoval, afterReload);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalConnectionCredentialsSurviveScenarioRemovalReloadAndAnEmptyDatabaseWithLocalProfiles()
    {
        static DbContextOptions<SataxisDbContext> SqlOptions() => new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder {
                DataSource = "localhost", InitialCatalog = "SATAxisDemoOriginTest_" + Guid.NewGuid().ToString("N"),
                IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
            }.ConnectionString, sql => sql.CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        await using var fixture = await TestFixture.CreateAsync(databaseOptions: SqlOptions());
        await fixture.TestData.LoadAsync("Carga para validar conservación de credenciales");
        await ExplicitGovernanceTestPolicies.ImmediateAsync(fixture.Db, nameof(TechnicalConnection));
        var directoryConnection = await fixture.Db.TechnicalConnections.SingleAsync(x => x.Code == "AD_NOVA_CONNECTION");
        var sqlConnection = await fixture.Db.TechnicalConnections.SingleAsync(
            x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL-CONNECTION");
        Assert.DoesNotContain("password", directoryConnection.ConfigurationJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", sqlConnection.ConfigurationJson, StringComparison.OrdinalIgnoreCase);
        var sqlConfiguration = JsonNode.Parse(sqlConnection.ConfigurationJson)!.AsObject();
        sqlConfiguration["sqlServer"] = "servidor-anterior.invalid";
        sqlConfiguration["sqlDatabase"] = "BD_ANTERIOR_FICTICIA";
        sqlConfiguration["sqlIntegratedSecurity"] = false;
        sqlConfiguration["credentialSource"] = "Manual";
        sqlConfiguration["username"] = "sql-test-user";
        sqlConnection.ConfigurationJson = sqlConfiguration.ToJsonString();
        await fixture.Db.SaveChangesAsync();
        const string directorySecret = "solo-prueba-de-recarga-sin-directorio-real";
        const string sqlSecret = "solo-prueba-de-recarga-sql-real";
        var originalDirectoryId = directoryConnection.Id;
        var originalSqlId = sqlConnection.Id;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva"
        }).Build();
        var protector = new ConfigurationSecretProtector(configuration);
        var console = new TechnicalConnectionConsoleApplicationService(fixture.Db, protector, PartialUpdateSqlFixture.Audit(fixture.Db));
        Assert.Equal(UseCaseHttpStatus.Ok, (await console.ReplaceCredentialsAsync(directoryConnection.PublicId,
            new ReplaceTechnicalConnectionCredentialsRequest
            {
                RowVersion = directoryConnection.RowVersion,
                Values = new() { ["password"] = directorySecret }
            })).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await console.ReplaceCredentialsAsync(sqlConnection.PublicId,
            new ReplaceTechnicalConnectionCredentialsRequest
            {
                RowVersion = sqlConnection.RowVersion,
                Values = new() { ["password"] = sqlSecret }
            })).Status);
        await fixture.TestData.RemoveAsync("Retiro que conserva credenciales protegidas");
        var savedDirectory = await fixture.Db.SystemParameters.SingleAsync(
            x => x.Key == "TestDataDirectoryConnectionProtected");
        var savedSql = await fixture.Db.SystemParameters.SingleAsync(
            x => x.Key == "TestDataSqlConnectionProtected");
        Assert.All(new[] { savedDirectory, savedSql }, saved =>
        {
            Assert.True(saved.IsSensitive);
            Assert.False(saved.IsEditable);
            Assert.True(protector.IsProtected(saved.Value));
        });
        Assert.DoesNotContain(directorySecret, savedDirectory.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(sqlSecret, savedSql.Value, StringComparison.Ordinal);
        Assert.Empty(await fixture.Db.TechnicalConnectionParameters.IgnoreQueryFilters().ToListAsync());

        await fixture.TestData.LoadAsync("Recarga sin pedir nuevamente las contraseñas");
        var reloadedDirectory = await fixture.Db.TechnicalConnections.SingleAsync(x => x.Code == "AD_NOVA_CONNECTION");
        var reloadedSql = await fixture.Db.TechnicalConnections.SingleAsync(
            x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL-CONNECTION");
        Assert.NotEqual(originalDirectoryId, reloadedDirectory.Id);
        Assert.NotEqual(originalSqlId, reloadedSql.Id);
        var directoryPassword = await fixture.Db.TechnicalConnectionParameters.SingleAsync(
            x => x.TechnicalConnectionId == reloadedDirectory.Id && x.Key == "password");
        var sqlPassword = await fixture.Db.TechnicalConnectionParameters.SingleAsync(
            x => x.TechnicalConnectionId == reloadedSql.Id && x.Key == "password");
        Assert.True(directoryPassword.IsSensitive);
        Assert.True(sqlPassword.IsSensitive);
        Assert.Equal(directorySecret, protector.Unprotect(directoryPassword.Value));
        Assert.Equal(sqlSecret, protector.Unprotect(sqlPassword.Value));
        Assert.DoesNotContain(directorySecret, reloadedDirectory.ConfigurationJson, StringComparison.Ordinal);
        Assert.DoesNotContain(sqlSecret, reloadedSql.ConfigurationJson, StringComparison.Ordinal);
        using (var reloadedSqlConfiguration = JsonDocument.Parse(reloadedSql.ConfigurationJson))
        {
            Assert.Equal("128.128.10.63", reloadedSqlConfiguration.RootElement.GetProperty("sqlServer").GetString());
            Assert.Equal("BancoFederalGestionComercial_PR1", reloadedSqlConfiguration.RootElement.GetProperty("sqlDatabase").GetString());
            Assert.False(reloadedSqlConfiguration.RootElement.GetProperty("sqlIntegratedSecurity").GetBoolean());
            Assert.Equal("sql-test-user", reloadedSqlConfiguration.RootElement.GetProperty("username").GetString());
        }

        var directoryProfilePath = Path.Combine(
            Path.GetTempPath(),
            $"sataxis-directory-{Guid.NewGuid():N}.protected");
        var sqlProfilePath = Path.Combine(
            Path.GetTempPath(),
            $"sataxis-sql-{Guid.NewGuid():N}.protected");
        try
        {
            await File.WriteAllTextAsync(directoryProfilePath, savedDirectory.Value);
            await File.WriteAllTextAsync(sqlProfilePath, savedSql.Value);
            await using var emptyFixture = await TestFixture.CreateAsync(
                directoryProfilePath: directoryProfilePath,
                sqlProfilePath: sqlProfilePath,
                databaseOptions: SqlOptions());
            await emptyFixture.TestData.LoadAsync("Carga en base vacía mediante perfiles locales protegidos");
            var directoryFromProfile = await emptyFixture.Db.TechnicalConnectionParameters.SingleAsync(
                x => x.TechnicalConnection!.Code == "AD_NOVA_CONNECTION" && x.Key == "password");
            var sqlFromProfile = await emptyFixture.Db.TechnicalConnectionParameters.SingleAsync(
                x => x.TechnicalConnection!.Code == "SATAXIS-TEST-CONN-COMM-SQL-CONNECTION" && x.Key == "password");
            Assert.Equal(directorySecret, protector.Unprotect(directoryFromProfile.Value));
            Assert.Equal(sqlSecret, protector.Unprotect(sqlFromProfile.Value));
            var sqlConnectionFromProfile = await emptyFixture.Db.TechnicalConnections.SingleAsync(
                x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL-CONNECTION");
            using (var sqlConfigurationFromProfile = JsonDocument.Parse(sqlConnectionFromProfile.ConfigurationJson))
            {
                Assert.Equal("128.128.10.63", sqlConfigurationFromProfile.RootElement.GetProperty("sqlServer").GetString());
                Assert.Equal("BancoFederalGestionComercial_PR1", sqlConfigurationFromProfile.RootElement.GetProperty("sqlDatabase").GetString());
                Assert.False(sqlConfigurationFromProfile.RootElement.GetProperty("sqlIntegratedSecurity").GetBoolean());
                Assert.Equal("sql-test-user", sqlConfigurationFromProfile.RootElement.GetProperty("username").GetString());
            }
            Assert.DoesNotContain(
                directorySecret,
                await File.ReadAllTextAsync(directoryProfilePath),
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                sqlSecret,
                await File.ReadAllTextAsync(sqlProfilePath),
                StringComparison.Ordinal);
            await emptyFixture.TestData.RemoveAsync("Actualizar perfiles locales antes del retiro");
            Assert.True(protector.IsProtected(await File.ReadAllTextAsync(directoryProfilePath)));
            Assert.True(protector.IsProtected(await File.ReadAllTextAsync(sqlProfilePath)));
        }
        finally
        {
            File.Delete(directoryProfilePath);
            File.Delete(sqlProfilePath);
        }
    }

    [Fact]
    public async Task LoadCreatesCampaignAuthorizationUsersAndAssociatesAdminWithoutOverwritingHistory()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var adminPasswordHash = await fixture.Db.SysUsers
            .Where(x => x.Username == "admin")
            .Select(x => x.PasswordHash)
            .SingleAsync();

        await fixture.TestData.LoadAsync("Usuarios para matriz de autorización");

        var usernames = new[]
        {
            TestDataScenarioPolicy.CampaignOwnerUsername,
            TestDataScenarioPolicy.AreaManagerUsername
        }.Concat(AccessAdministrationTestData.BuiltInRoleUsers.Select(x => x.Username))
            .Append(AccessAdministrationTestData.CreateChangeApproverUser(
                TestDataScenarioPolicy.IndependentAccessApproverRoleCode).Username)
            .ToArray();
        var users = await fixture.Db.SysUsers
            .Where(x => usernames.Contains(x.Username))
            .ToDictionaryAsync(x => x.Username, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(11, users.Count);
        var passwordHasher = new Pbkdf2PasswordHasher();
        Assert.All(users.Values, user =>
        {
            Assert.True(user.IsActive);
            Assert.False(user.MustChangePassword);
            Assert.True(passwordHasher.VerifyPassword(TestDataScenarioPolicy.AuthorizationUserPassword, user.PasswordHash));
        });
        Assert.All(AccessAdministrationTestData.BuiltInRoleUsers, profile =>
            Assert.Null(users[profile.Username].PersonId));
        Assert.Null(users[AccessAdministrationTestData.CreateChangeApproverUser(
            TestDataScenarioPolicy.IndependentAccessApproverRoleCode).Username].PersonId);

        var ownerPerson = await fixture.Db.Persons.SingleAsync(x => x.Id == users[TestDataScenarioPolicy.CampaignOwnerUsername].PersonId);
        var areaManagerPerson = await fixture.Db.Persons.SingleAsync(x => x.Id == users[TestDataScenarioPolicy.AreaManagerUsername].PersonId);
        Assert.Equal("macosta", users[TestDataScenarioPolicy.CampaignOwnerUsername].Username);
        Assert.Equal("María Acosta", ownerPerson.FullName);
        Assert.Equal("jgarcia", users[TestDataScenarioPolicy.AreaManagerUsername].Username);
        Assert.Equal("Juan García", areaManagerPerson.FullName);
        Assert.All(users.Values, user => Assert.True(passwordHasher.VerifyPassword("novasys123", user.PasswordHash)));
        Assert.Equal(ownerPerson.CompanyId, areaManagerPerson.CompanyId);
        Assert.False(await fixture.Db.Persons.IgnoreQueryFilters().AnyAsync(x => x.EmployeeNumber == "AUTH-MATRIX-EXTERNAL-001"));
        Assert.False(await fixture.Db.SysUsers.IgnoreQueryFilters().AnyAsync(x => x.Username == "certificador.externo.demo"));

        var assignedRoles = await (
                from assignment in fixture.Db.SysUserRoles
                join user in fixture.Db.SysUsers on assignment.SysUserId equals user.Id
                join role in fixture.Db.SysRoles on assignment.SysRoleId equals role.Id
                where usernames.Contains(user.Username)
                select new { user.Username, role.Code })
            .ToListAsync();
        Assert.Contains(assignedRoles, x => x.Username == TestDataScenarioPolicy.CampaignOwnerUsername && x.Code == SysRoleCodes.Certifier);
        Assert.Contains(assignedRoles, x => x.Username == TestDataScenarioPolicy.AreaManagerUsername && x.Code == SysRoleCodes.AreaManager);
        Assert.All(AccessAdministrationTestData.BuiltInRoleUsers, profile =>
            Assert.Contains(assignedRoles, x => x.Username == profile.Username && x.Code == profile.RoleCode));

        var independentApproverRole = await fixture.Db.SysRoles.SingleAsync(
            x => x.Code == TestDataScenarioPolicy.IndependentAccessApproverRoleCode);
        await NotificationAccessPolicy.LoadTaskPermissionsAsync(
            fixture.Db, [independentApproverRole], CancellationToken.None);
        AssertChangeApproverPermissions(independentApproverRole);
        await AssertChangeApproverGroupsAsync(fixture.Db, independentApproverRole, isDemo: false);
        Assert.Contains(assignedRoles, x => x.Username == "aprobadorcambios"
            && x.Code == TestDataScenarioPolicy.IndependentAccessApproverRoleCode);
        var approverGroupIds = await fixture.Db.SysGroupRoles
            .Where(x => x.SysRoleId == independentApproverRole.Id)
            .Select(x => x.SysGroupId).ToArrayAsync();

        Assert.Empty(await fixture.Db.CertificationCampaigns.ToListAsync());

        var admin = await fixture.Db.SysUsers.SingleAsync(x => x.Username == "admin");
        Assert.Equal(adminPasswordHash, admin.PasswordHash);
        Assert.Equal(SysRoleCodes.SuperAdministrator, await (
                from assignment in fixture.Db.SysUserRoles
                join role in fixture.Db.SysRoles on assignment.SysRoleId equals role.Id
                where assignment.SysUserId == admin.Id
                select role.Code)
            .SingleAsync());
        var adminPerson = await fixture.Db.Persons.SingleAsync(x => x.Id == admin.PersonId);
        Assert.Equal("Ana", adminPerson.FirstName);
        Assert.Equal("Acosta", adminPerson.LastName);

        await fixture.TestData.RemoveAsync("Retiro de usuarios para matriz de autorización");
        fixture.Db.ChangeTracker.Clear();
        Assert.Empty(await fixture.Db.SysUsers.IgnoreQueryFilters().Where(x => usernames.Contains(x.Username)).ToListAsync());
        Assert.Empty(await fixture.Db.SysRoles.IgnoreQueryFilters()
            .Where(x => x.Code == TestDataScenarioPolicy.IndependentAccessApproverRoleCode)
            .ToListAsync());
        Assert.False(await fixture.Db.SysGroups.IgnoreQueryFilters().AnyAsync(x => approverGroupIds.Contains(x.Id)));
        Assert.False(await fixture.Db.SysGroupRoles.IgnoreQueryFilters().AnyAsync(x => approverGroupIds.Contains(x.SysGroupId)));
        Assert.False(await fixture.Db.SysUserGroups.IgnoreQueryFilters().AnyAsync(x => approverGroupIds.Contains(x.SysGroupId)));
        Assert.Null((await fixture.Db.SysUsers.IgnoreQueryFilters().SingleAsync(x => x.Username == "admin")).PersonId);
    }

    [Fact]
    public async Task LoadPreservesAnExistingAdminPersonAssociation()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var productionCompany = new Company { Code = "PROD-COMPANY", Name = "Empresa productiva" };
        fixture.Db.Companies.Add(productionCompany);
        await fixture.Db.SaveChangesAsync();
        var productionPerson = new Person
        {
            EmployeeNumber = "PROD-ADMIN-001",
            FirstName = "Persona",
            LastName = "Administradora",
            Email = "admin.production@example.invalid",
            EmploymentStatus = "Active",
            CompanyId = productionCompany.Id
        };
        fixture.Db.Persons.Add(productionPerson);
        await fixture.Db.SaveChangesAsync();
        var admin = await fixture.Db.SysUsers.SingleAsync(x => x.Username == "admin");
        admin.PersonId = productionPerson.Id;
        await fixture.Db.SaveChangesAsync();

        await fixture.TestData.LoadAsync("Conservar Persona existente del administrador");
        fixture.Db.ChangeTracker.Clear();

        Assert.Equal(
            productionPerson.Id,
            (await fixture.Db.SysUsers.SingleAsync(x => x.Username == "admin")).PersonId);
        await fixture.TestData.RemoveAsync("Retiro sin tocar Persona productiva");
        fixture.Db.ChangeTracker.Clear();
        Assert.Equal(
            productionPerson.Id,
            (await fixture.Db.SysUsers.SingleAsync(x => x.Username == "admin")).PersonId);
        Assert.True(await fixture.Db.Persons.AnyAsync(x => x.Id == productionPerson.Id));
    }

    [Fact]
    public async Task LoadIncludesEveryDefinitionDocumentedFromTheLocalInstallation()
    {
        await using var fixture = await TestFixture.CreateAsync();

        await fixture.TestData.LoadAsync("Incorporar definiciones documentadas de la instalación local");

        var companyId = await fixture.Db.Companies
            .Where(x => x.PublicId == DefaultCompanyDefinition.PublicId)
            .Select(x => x.Id)
            .SingleAsync();
        Assert.Equal(1, await fixture.Db.Companies.CountAsync());
        Assert.Equal(DefaultCompanyDefinition.Code, await fixture.Db.Companies
            .Where(x => x.Id == companyId)
            .Select(x => x.Code)
            .SingleAsync());

        var unitTypeCodes = await fixture.Db.OrganizationUnitTypes.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .Select(x => x.Code)
            .OrderBy(x => x)
            .ToArrayAsync();
        Assert.Contains("AREA", unitTypeCodes);
        Assert.Contains("BRANCH", unitTypeCodes);
        Assert.Contains("DEPARTMENT", unitTypeCodes);
        Assert.Contains("DIRECTION", unitTypeCodes);
        Assert.Contains("ZONE", unitTypeCodes);
        Assert.DoesNotContain("REGION", unitTypeCodes);

        var expectedUnitCodes = new[]
        {
            "AREA_SUCURSALES",
            "SUCURSAL_PR1_SUCURSAL1", "SUCURSAL_PR1_SUCURSAL2", "SUCURSAL_PR1_SUCURSAL3",
            "SUCURSAL_PR1_SUCURSAL4", "SUCURSAL_PR1_SUCURSAL5", "SUCURSAL_PR1_SUCURSAL6",
            "SUCURSAL_PR1_SUCURSAL7", "SUCURSAL_PR1_SUCURSAL8", "SUCURSAL_PR1_SUCURSAL9",
            "SUCURSAL_PR1_SUCURSAL10", "SUCURSAL_PR1_SUCURSAL11",
            "ZONA_CARLOS_PAZ", "ZONA_CORDOBA_CAPITAL", "ZONA_RIO_CUARTO", "ZONA_VILLA_MARIA"
        }.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var unitCodes = await fixture.Db.OrganizationUnits.AsNoTracking()
            .Where(x => x.CompanyId == companyId && expectedUnitCodes.Contains(x.Code))
            .Select(x => x.Code)
            .OrderBy(x => x)
            .ToArrayAsync();
        Assert.Equal(expectedUnitCodes, unitCodes);

        var expectedPositionCodes = new[]
        {
            "POS_ASISTENTE_OPERATIVO", "POS_CAJERO", "POS_GERENTE_ZONAL", "POS_LIDER_SUCURSALES"
        };
        var positionCodes = await fixture.Db.Positions.AsNoTracking()
            .Where(x => expectedPositionCodes.Contains(x.Code))
            .Select(x => x.Code)
            .OrderBy(x => x)
            .ToArrayAsync();
        Assert.Equal(expectedPositionCodes, positionCodes);

        var expectedLaborRoleCodes = new[]
        {
            "RLAB_ASISTENTE_OPERATIVO", "RLAB_CAJERO", "RLAB_GENERICO", "RLAB_GERENTE_SUCURSAL", "RLAB_GERENTE_ZONAL", "RLAB_LIDER_SUCURSALES",
            "RLAB_SUC_1", "RLAB_SUC_2", "RLAB_SUC_3", "RLAB_SUC_4", "RLAB_SUC_5", "RLAB_SUC_6",
            "RLAB_SUC_7", "RLAB_SUC_8", "RLAB_SUC_9", "RLAB_SUC_10", "RLAB_SUC_11",
            "RLAB_ZONA_CARLOS_PAZ", "RLAB_ZONA_CORDOBA_CAPITAL", "RLAB_ZONA_RIO_CUARTO", "RLAB_ZONA_VILLA_MARIA"
        }.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var laborRoleCodes = await fixture.Db.LaborRoles.AsNoTracking()
            .Where(x => expectedLaborRoleCodes.Contains(x.Code))
            .Select(x => x.Code)
            .OrderBy(x => x)
            .ToArrayAsync();
        Assert.Equal(expectedLaborRoleCodes, laborRoleCodes);

        var documentedUnitPositions = await (
                from unitPosition in fixture.Db.OrganizationUnitPositions.AsNoTracking()
                join unit in fixture.Db.OrganizationUnits.AsNoTracking() on unitPosition.OrganizationUnitId equals unit.Id
                join position in fixture.Db.Positions.AsNoTracking() on unitPosition.PositionId equals position.Id
                where expectedUnitCodes.Contains(unit.Code) && expectedPositionCodes.Contains(position.Code)
                select new { UnitCode = unit.Code, PositionCode = position.Code })
            .ToListAsync();
        Assert.Equal(27, documentedUnitPositions.Count);

        var staffedUnitPositions = await (
                from assignment in fixture.Db.PersonOrganizationalAssignments.AsNoTracking()
                join unitPosition in fixture.Db.OrganizationUnitPositions.AsNoTracking() on assignment.OrganizationUnitPositionId equals unitPosition.Id
                join unit in fixture.Db.OrganizationUnits.AsNoTracking() on unitPosition.OrganizationUnitId equals unit.Id
                join position in fixture.Db.Positions.AsNoTracking() on unitPosition.PositionId equals position.Id
                where assignment.IsPrimary && expectedUnitCodes.Contains(unit.Code) && expectedPositionCodes.Contains(position.Code)
                select new { UnitCode = unit.Code, PositionCode = position.Code })
            .Distinct()
            .ToListAsync();
        Assert.Equal(27, staffedUnitPositions.Count);

        var documentedPositionRoles = await (
                from link in fixture.Db.PositionLaborRoles.AsNoTracking()
                join position in fixture.Db.Positions.AsNoTracking() on link.PositionId equals position.Id
                join laborRole in fixture.Db.LaborRoles.AsNoTracking() on link.LaborRoleId equals laborRole.Id
                where expectedPositionCodes.Contains(position.Code) && expectedLaborRoleCodes.Contains(laborRole.Code)
                select new { PositionCode = position.Code, LaborRoleCode = laborRole.Code })
            .ToListAsync();
        Assert.Equal(8, documentedPositionRoles.Count);

        var documentedContextRoles = await (
                from link in fixture.Db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                join unitPosition in fixture.Db.OrganizationUnitPositions.AsNoTracking() on link.OrganizationUnitPositionId equals unitPosition.Id
                join unit in fixture.Db.OrganizationUnits.AsNoTracking() on unitPosition.OrganizationUnitId equals unit.Id
                join position in fixture.Db.Positions.AsNoTracking() on unitPosition.PositionId equals position.Id
                join laborRole in fixture.Db.LaborRoles.AsNoTracking() on link.LaborRoleId equals laborRole.Id
                where expectedUnitCodes.Contains(unit.Code)
                      && expectedPositionCodes.Contains(position.Code)
                      && expectedLaborRoleCodes.Contains(laborRole.Code)
                select new { UnitCode = unit.Code, LaborRoleCode = laborRole.Code })
            .ToListAsync();
        Assert.Equal(26, documentedContextRoles.Count);

        var documentedEmployeeNumbers = Enumerable.Range(1, 13)
            .Select(TestDataScenarioPolicy.EmployeeNumber)
            .ToArray();
        var documentedPeople = await fixture.Db.Persons.AsNoTracking()
            .Where(x => documentedEmployeeNumbers.Contains(x.EmployeeNumber))
            .OrderBy(x => x.EmployeeNumber)
            .Select(x => new { x.EmployeeNumber, x.FirstName, x.LastName })
            .ToArrayAsync();
        Assert.Equal(new[]
        {
            "María Acosta", "Juan García", "Laura Sosa", "Diego Silva", "Ana Benítez", "Paula Navarro",
            "Nicolás López", "Valentina Torres", "Lucía Suárez", "Tomás Álvarez", "Camila Rojas",
            "Julián Acosta", "Carolina Herrera"
        }, documentedPeople.Select(x => x.FirstName + " " + x.LastName).ToArray());
        Assert.Equal(0, await fixture.Db.Persons.CountAsync(x => x.EmployeeNumber.StartsWith("D")));

        var expectedAccountNames = new[]
        {
            "abenitez_pr1", "cherrera_pr1", "crojas_pr1", "dsilva_pr1", "jacosta_pr1", "jgarcia_pr1",
            "lsosa_pr1", "lsuarez_pr1", "macosta_pr1", "nlopez_pr1", "pnavarro_pr1", "talvarez_pr1", "vtorres_pr1"
        };
        var accountNames = await fixture.Db.Accounts.AsNoTracking()
            .Where(x => x.Source == "Active Directory")
            .Select(x => x.Username)
            .OrderBy(x => x)
            .ToArrayAsync();
        Assert.Equal(expectedAccountNames.OrderBy(x => x, StringComparer.Ordinal), accountNames);
        Assert.DoesNotContain(accountNames, name => name.EndsWith("sql", StringComparison.Ordinal));
        Assert.DoesNotContain("asd", accountNames);

        Assert.Equal(1, await fixture.Db.TechnicalPlatforms.CountAsync(x => x.Code == "PLAT_WINDOWS_AD"));
        Assert.False(await fixture.Db.TechnicalPlatforms.IgnoreQueryFilters().AnyAsync(x => x.Code == "PLAT_SQL_GESTION_COMERCIAL"));
        Assert.Equal(1, await fixture.Db.TechnicalPlatforms.CountAsync(x => x.Code == "PLAT_SQL_SERVER"));
        Assert.Equal(TestDataScenarioPolicy.TechnicalPlatformCount, await fixture.Db.TechnicalPlatforms.CountAsync());
        Assert.Equal(1, await fixture.Db.Connectors.CountAsync(x => x.Code == "AD_NOVA"));
        Assert.Equal(1, await fixture.Db.Connectors.CountAsync(x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL"));
        Assert.Equal(1, await fixture.Db.Connectors.CountAsync(x => x.Code == "SQL_SAT_CONTROL_STAGE"));
        Assert.Equal(1, await fixture.Db.Connectors.CountAsync(x => x.Code == "SQL_SW_SECURITY"));
        Assert.Equal(1, await fixture.Db.Connectors.CountAsync(x => x.Code == "SAP"));
        Assert.Equal(5, await fixture.Db.Connectors.CountAsync());
        var connectorId = await fixture.Db.Connectors
            .Where(x => x.Code == "AD_NOVA")
            .Select(x => x.Id)
            .SingleAsync();
        var technicalConnectionId = await fixture.Db.Connectors
            .Where(x => x.Id == connectorId)
            .Select(x => x.TechnicalConnectionId)
            .SingleAsync();
        var connectorConfigurationJson = await fixture.Db.Connectors.AsNoTracking()
            .Where(x => x.Id == connectorId)
            .Select(x => x.TechnicalConnection.ConfigurationJson)
            .SingleAsync();
        var windowsAdPlatformId = await fixture.Db.TechnicalPlatforms
            .Where(x => x.Code == "PLAT_WINDOWS_AD")
            .Select(x => x.Id)
            .SingleAsync();
        var sqlPlatformId = await fixture.Db.TechnicalPlatforms
            .Where(x => x.Code == "PLAT_SQL_SERVER")
            .Select(x => x.Id)
            .SingleAsync();
        Assert.Equal(windowsAdPlatformId, await fixture.Db.Connectors
            .Where(x => x.Code == "AD_NOVA")
            .Select(x => x.TechnicalConnection.TechnicalPlatformId)
            .SingleAsync());
        Assert.Equal(sqlPlatformId, await fixture.Db.Connectors
            .Where(x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL")
            .Select(x => x.TechnicalConnection.TechnicalPlatformId)
            .SingleAsync());
        var commercialModificationPermission = await fixture.Db.TechnicalPermissions.AsNoTracking()
            .Where(x => x.Code == "SATAXIS-TEST-COMM-PERM-MODIFY")
            .Select(x => new
            {
                x.Name,
                ResourceCode = x.TechnicalAccessResource!.Code,
                x.TechnicalAccessResource.ExternalReference
            })
            .SingleAsync();
        Assert.Equal("Gestión Comercial · Modificación", commercialModificationPermission.Name);
        Assert.Equal("SATAXIS-TEST-COMM-RES-MODIFY", commercialModificationPermission.ResourceCode);
        Assert.Equal("SATAXIS_COMM_MODIFY_PR1", commercialModificationPermission.ExternalReference);
        Assert.False(await fixture.Db.TechnicalPermissions.AsNoTracking()
            .AnyAsync(x => x.Code == "SATAXIS-TEST-COMM-PERM-CHANGE"));
        using (var connectorConfiguration = JsonDocument.Parse(connectorConfigurationJson))
        {
            var configuration = connectorConfiguration.RootElement;
            Assert.Equal("nova.com.ar", configuration.GetProperty("ldapServer").GetString());
            Assert.Equal("nova.com.ar", configuration.GetProperty("domainDns").GetString());
            Assert.Equal("nova", configuration.GetProperty("domainNetbios").GetString());
            Assert.Equal("administrador_ejemplo", configuration.GetProperty("username").GetString());
            Assert.False(configuration.TryGetProperty("password", out _));
        }

        var adConnector = await fixture.Db.Connectors.AsNoTracking()
            .Include(x => x.TechnicalConnection)
            .SingleAsync(x => x.Id == connectorId);
        Assert.Equal("OU=SATAxis_PR1,DC=nova,DC=com,DC=ar",
            ConnectorLdapSearchConfiguration.ResolveBaseDn(adConnector, "OU=SATAxis,DC=nova,DC=com,DC=ar"));
        var commercialConfigurationJson = await fixture.Db.TechnicalConnections.AsNoTracking()
            .Where(x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL-CONNECTION")
            .Select(x => x.ConfigurationJson)
            .SingleAsync();
        using (var commercialConfiguration = JsonDocument.Parse(commercialConfigurationJson))
        {
            Assert.Equal("128.128.10.63", commercialConfiguration.RootElement.GetProperty("sqlServer").GetString());
            Assert.Equal("BancoFederalGestionComercial_PR1", commercialConfiguration.RootElement.GetProperty("sqlDatabase").GetString());
        }

        var expectedApplicationCodes = new[]
        {
            "452-Intranet", "516-Gestar", "523-Factoring", "570-TM", "629-Tarjetas Web", "639-Mundo Bancor",
            "723-Tablero de Control Cliente Unico", "754-MERCAP-Unitrade Web Sucursales", "760-Débito Directo",
            "811-Workplace", "812-I-Sol", "AD_EMPRESARIAL", "Internet"
        }.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var applicationCodes = await fixture.Db.BusinessApplications.AsNoTracking()
            .Where(x => expectedApplicationCodes.Contains(x.Code))
            .Select(x => x.Code)
            .OrderBy(x => x)
            .ToArrayAsync();
        Assert.Equal(expectedApplicationCodes, applicationCodes);
        // El catálogo de sucursales del 13/10 agregó cinco vínculos AD reales al set.
        var branchAdApplicationCodes = new[]
        {
            "563-Préstamos Web 40", "582-Mercado de Cambio Web", "707-Caratulas Legajos Web",
            "733-Sistema Integral de Valores", "781-Tcw Empresas"
        };
        var branchAdBindings = await fixture.Db.BusinessApplicationConnectors.AsNoTracking()
            .Where(x => x.ConnectorId == connectorId && branchAdApplicationCodes.Contains(x.BusinessApplication.Code))
            .Select(x => x.BusinessApplication.Code).ToArrayAsync();
        Assert.Equal(branchAdApplicationCodes.Order(StringComparer.Ordinal), branchAdBindings.Order(StringComparer.Ordinal));
        Assert.Equal(TestDataScenarioPolicy.GeneratedApplicationCount + TestDataScenarioPolicy.DocumentedApplicationCount + 1 + branchAdApplicationCodes.Length, await fixture.Db.BusinessApplicationConnectors.AsNoTracking()
            .CountAsync(x => x.ConnectorId == connectorId));

        var expectedPermissionCodes = new[]
        {
            "452_Intranet", "629_TarjetasWeb", "639_MundoBancor", "723_TableroDeControl",
            "754SUC_reportes", "754SUC_trading", "754SUC_autorizador", "760_Debito_Directo", "811_Workplace_ADSync", "812_ISol",
            "Factoring_Superoper", "Factoring_Asistoper", "GrupoGenerico1", "GrupoGenerico2", "Navegacion_Estandar", "Rol_Gerente", "Rol_Gerente_Zonal",
            "SUCURSAL_1", "SUCURSAL_2", "SUCURSAL_3", "SUCURSAL_4", "SUCURSAL_5",
            "SUCURSAL_6", "SUCURSAL_7", "SUCURSAL_8", "SUCURSAL_9", "SUCURSAL_10",
            "SUCURSAL_11", "TRNL_POAOSR", "TRNL_PTCAJE", "TRNL_PCGERE", "TRNN_POAOSR", "TRNN_PTCAJE", "TRNN_PCGERE"
        }.Select(code => "AD - " + code).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var permissionCodes = (await fixture.Db.TechnicalPermissions.AsNoTracking()
            .Where(x => x.ConnectorId == connectorId && expectedPermissionCodes.Contains(x.Code))
            .Select(x => x.Code)
            .ToArrayAsync())
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expectedPermissionCodes, permissionCodes);

        var documentedPermissionTargets = await fixture.Db.TechnicalPermissions.AsNoTracking()
            .Where(x => x.ConnectorId == connectorId && expectedPermissionCodes.Contains(x.Code))
            .Select(x => new
            {
                x.Code,
                x.PublicId,
                ApplicationCode = x.BusinessApplication!.Code,
                ResourceCode = x.TechnicalAccessResource!.Code,
                ResourcePublicId = x.TechnicalAccessResource.PublicId,
                x.TechnicalAccessResource.ExternalReference,
                x.TechnicalAccessResource.ExternalReferenceType
            })
            .ToArrayAsync();
        Assert.All(documentedPermissionTargets, target =>
        {
            var initialCode = target.Code["AD - ".Length..];
            Assert.Equal($"RES-{initialCode}", target.ResourceCode);
            Assert.Equal(initialCode + "_PR1", target.ExternalReference);
            Assert.Equal("SamAccountName", target.ExternalReferenceType);
            Assert.Equal(TestDataPublicIds.For<TechnicalPermission>(target.ApplicationCode,
                "PR1_" + initialCode), target.PublicId);
            Assert.Equal(TestDataPublicIds.For<TechnicalAccessResource>(target.ApplicationCode,
                "RES-PR1_" + initialCode), target.ResourcePublicId);
        });

        var expectedRolePermissionPairs = new[]
        {
            ("RLAB_GERENTE_SUCURSAL", "452_Intranet"), ("RLAB_GERENTE_SUCURSAL", "TRNN_PCGERE"),
            ("RLAB_GERENTE_SUCURSAL", "TRNL_PCGERE"), ("RLAB_GERENTE_SUCURSAL", "629_TarjetasWeb"),
            ("RLAB_GERENTE_SUCURSAL", "723_TableroDeControl"), ("RLAB_GERENTE_SUCURSAL", "Factoring_Asistoper"),
            ("RLAB_GERENTE_SUCURSAL", "Navegacion_Estandar"), ("RLAB_GERENTE_SUCURSAL", "754SUC_reportes"),
            ("RLAB_GERENTE_SUCURSAL", "754SUC_trading"), ("RLAB_GERENTE_SUCURSAL", "754SUC_autorizador"),
            ("RLAB_GERENTE_SUCURSAL", "639_MundoBancor"), ("RLAB_GERENTE_SUCURSAL", "811_Workplace_ADSync"),
            ("RLAB_CAJERO", "TRNN_PTCAJE"), ("RLAB_CAJERO", "TRNL_PTCAJE"),
            ("RLAB_CAJERO", "452_Intranet"), ("RLAB_CAJERO", "754SUC_reportes"),
            ("RLAB_CAJERO", "760_Debito_Directo"), ("RLAB_CAJERO", "629_TarjetasWeb"),
            ("RLAB_CAJERO", "811_Workplace_ADSync"), ("RLAB_CAJERO", "Navegacion_Estandar"),
            ("RLAB_ASISTENTE_OPERATIVO", "TRNN_POAOSR"), ("RLAB_ASISTENTE_OPERATIVO", "TRNL_POAOSR"),
            ("RLAB_ASISTENTE_OPERATIVO", "452_Intranet"), ("RLAB_ASISTENTE_OPERATIVO", "629_TarjetasWeb"),
            ("RLAB_ASISTENTE_OPERATIVO", "723_TableroDeControl"), ("RLAB_ASISTENTE_OPERATIVO", "754SUC_reportes"),
            ("RLAB_ASISTENTE_OPERATIVO", "811_Workplace_ADSync"), ("RLAB_ASISTENTE_OPERATIVO", "Factoring_Superoper"),
            ("RLAB_ASISTENTE_OPERATIVO", "Navegacion_Estandar"),
            // Requisito incorporado al catálogo de sucursales el 13/10.
            ("RLAB_ASISTENTE_OPERATIVO", "639_MundoBancor"),
            ("RLAB_GERENTE_ZONAL", "452_Intranet"), ("RLAB_GERENTE_ZONAL", "Rol_Gerente_Zonal"),
            ("RLAB_GERENTE_ZONAL", "Navegacion_Estandar"), ("RLAB_GERENTE_ZONAL", "639_MundoBancor"),
            ("RLAB_LIDER_SUCURSALES", "452_Intranet"), ("RLAB_LIDER_SUCURSALES", "Navegacion_Estandar"),
            ("RLAB_LIDER_SUCURSALES", "Rol_Gerente"), ("RLAB_LIDER_SUCURSALES", "629_TarjetasWeb"),
            ("RLAB_LIDER_SUCURSALES", "812_ISol")
        }.Concat(Enumerable.Range(1, TestDataScenarioPolicy.BranchCount)
            .Select(branch => ($"RLAB_SUC_{branch}", $"SUCURSAL_{branch}")))
            .Select(x => $"{x.Item1}|AD - {x.Item2}")
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        var actualRolePermissionPairs = (await (
                from requirement in fixture.Db.LaborRoleTechnicalPermissionRequirements.AsNoTracking()
                join laborRole in fixture.Db.LaborRoles.AsNoTracking() on requirement.LaborRoleId equals laborRole.Id
                join permission in fixture.Db.TechnicalPermissions.AsNoTracking() on requirement.TechnicalPermissionId equals permission.Id
                where expectedLaborRoleCodes.Contains(laborRole.Code) && expectedPermissionCodes.Contains(permission.Code)
                select laborRole.Code + "|" + permission.Code)
            .ToArrayAsync())
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expectedRolePermissionPairs, actualRolePermissionPairs);

        var documentedLaborRoleIds = await fixture.Db.LaborRoles.AsNoTracking()
            .Where(x => expectedLaborRoleCodes.Contains(x.Code))
            .Select(x => x.Id)
            .ToArrayAsync();
        Assert.Equal(2, await fixture.Db.LaborRoleTechnicalRoleRequirements.AsNoTracking()
            .CountAsync(x => documentedLaborRoleIds.Contains(x.LaborRoleId)));

        var documentedPersonIds = await fixture.Db.Persons.AsNoTracking()
            .Where(x => documentedEmployeeNumbers.Contains(x.EmployeeNumber))
            .Select(x => x.Id)
            .ToArrayAsync();
        var documentedAccounts = await fixture.Db.Accounts.AsNoTracking()
            .Where(x => x.PersonId.HasValue && documentedPersonIds.Contains(x.PersonId.Value)
                && x.TechnicalPlatformId == windowsAdPlatformId)
            .Select(x => new { x.Id, PersonId = x.PersonId!.Value, x.Username, x.Domain, x.Source })
            .ToArrayAsync();
        Assert.Equal(TestDataScenarioPolicy.ReusedDocumentedPersonCount, documentedAccounts.Length);
        // Las mismas Personas también tienen su Cuenta independiente de SoftwareSecurity.
        Assert.Equal(TestDataScenarioPolicy.ReusedDocumentedPersonCount, await fixture.Db.Accounts.AsNoTracking()
            .CountAsync(x => x.PersonId.HasValue && documentedPersonIds.Contains(x.PersonId.Value)
                && x.TechnicalPlatformId == sqlPlatformId));
        Assert.All(documentedAccounts, account =>
        {
            Assert.Equal("Active Directory", account.Source);
            Assert.Equal(string.Empty, account.Domain);
            Assert.DoesNotContain("sql", account.Username, StringComparison.OrdinalIgnoreCase);
        });

        var documentedAccountIds = documentedAccounts.Select(x => x.Id).ToArray();
        var documentedApplicationConnectorAccountRecipients = await fixture.Db.ApplicationConnectorAccountRecipients.AsNoTracking()
            .Include(x => x.AccountTechnicalConnection)
            .Where(x => documentedAccountIds.Contains(x.AccountTechnicalConnection.AccountId))
            .ToArrayAsync();
        Assert.All(documentedApplicationConnectorAccountRecipients, relation => Assert.Equal("Active", relation.Status));
        await AssertAccountsHaveOnlyExpectedRecipientsAsync(fixture);

        var documentedPermissionAssignments = await fixture.Db.AccountTechnicalPermissionAssignments.AsNoTracking()
            .Where(x => documentedAccountIds.Contains(x.AccountId))
            .ToArrayAsync();
        Assert.Empty(documentedPermissionAssignments);
        Assert.Equal(0, await fixture.Db.AccountTechnicalRoleAssignments.AsNoTracking()
            .CountAsync(x => documentedAccountIds.Contains(x.AccountId)));

        var documentedAccountTechnicalConnections = await fixture.Db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => documentedAccountIds.Contains(x.AccountId))
            .ToArrayAsync();
        Assert.Equal(TestDataScenarioPolicy.ReusedDocumentedPersonCount, documentedAccountTechnicalConnections.Length);
        Assert.All(documentedAccountTechnicalConnections, relation =>
        {
            Assert.Equal(technicalConnectionId, relation.TechnicalConnectionId);
            Assert.Null(relation.ExternalAccountId);
            Assert.Equal(AccountTechnicalConnectionResolutionStatuses.PendingResolution, relation.ResolutionStatus);
        });
        Assert.Equal(1, await fixture.Db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
            .CountAsync(x => documentedPersonIds.Contains(x.PersonId)));
        await AssertEnterpriseAdScenarioAsync(fixture);
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task PolicySynchronizationAddsNewExpectedApplicationToTheSolePlatformAccount()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Preparar cambio de acceso esperado para una Cuenta propia del fixture");
        await ConfigureAutomaticExistingAccountLinkingAsync(fixture.Db);
        var account = await CreateIsolatedDirectoryAccountAsync(fixture.Db, "unica-candidata");
        var secondApprover = new SysUser { Username = "qa-segundo-aprobador", DisplayName = "Segundo aprobador del fixture", IsActive = true };
        fixture.Db.Add(secondApprover);
        await fixture.Db.SaveChangesAsync();
        fixture.Db.Add(new SysUserRole { SysUserId = secondApprover.Id,
            SysRoleId = await fixture.Db.SysRoles.Where(x => x.Code == SysRoleCodes.SuperAdministrator).Select(x => x.Id).SingleAsync() });
        await fixture.Db.SaveChangesAsync();
        var cajeroLaborRoleId = await fixture.Db.LaborRoles
            .Where(x => x.Code == "RLAB_CAJERO")
            .Select(x => x.Id)
            .SingleAsync();
        var permission = await fixture.Db.TechnicalPermissions
            .SingleAsync(x => x.Code == "AD - Rol_Gerente");
        var grantOperation = await fixture.Db.TechnicalPermissionOperations
            .SingleAsync(x => x.TechnicalPermissionId == permission.Id
                              && x.OperationType == TechnicalPermissionOperationTypes.Grant
                              && x.Status == "Active");
        grantOperation.ExecutionMode = TechnicalPermissionExecutionModes.Automatic;
        var permissionConnector = await fixture.Db.Connectors
            .SingleAsync(x => x.Id == permission.ConnectorId);
        var permissionTechnicalConnection = await fixture.Db.TechnicalConnections
            .SingleAsync(x => x.Id == permissionConnector.TechnicalConnectionId);
        permissionTechnicalConnection.Type = TechnicalConnectionTypes.ActiveDirectoryLdap;
        permissionConnector.SupportsRemediation = true;
        permissionConnector.ReadOnlyMode = false;
        var gestarApplicationId = permission.BusinessApplicationId;

        // El escenario sólo crea receptores con acceso esperado. Gestar todavía
        // no está requerido para esta Cuenta; no hay un receptor previo que retirar.

        Assert.False(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.AccountTechnicalConnection.AccountId == account.Id
            && x.BusinessApplicationConnector.BusinessApplicationId == gestarApplicationId
            && x.BusinessApplicationConnector.ConnectorId == permission.ConnectorId
            && !x.IsDeleted));

        fixture.Db.LaborRoleTechnicalPermissionRequirements.Add(new LaborRoleTechnicalPermissionRequirement
        {
            LaborRoleId = cajeroLaborRoleId,
            TechnicalPermissionId = permission.Id
        });
        fixture.Db.SystemParameters.Add(Parameter(
            WorkerDispatchParameterKeys.TechnicalAccessChange,
            WorkerDispatchModes.Manual));
        await fixture.Db.SaveChangesAsync();

        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter(),
            new ExecutionQueueService(fixture.Db));
        var origin = new ExecutionQueueItem { JobType = "LaborRoleModelApplicationChangeTechnicalComposition",
            EntityType = nameof(LaborRole), EntityId = cajeroLaborRoleId };
        var anotherOrigin = new ExecutionQueueItem { JobType = origin.JobType, EntityType = origin.EntityType, EntityId = origin.EntityId };
        var blockedIdentityOrigin = new ExecutionQueueItem { JobType = origin.JobType, EntityType = origin.EntityType, EntityId = origin.EntityId };
        var verifiedIdentityOrigin = new ExecutionQueueItem { JobType = origin.JobType, EntityType = origin.EntityType, EntityId = origin.EntityId };
        fixture.Db.ExecutionQueueItems.AddRange(
            origin,
            anotherOrigin,
            blockedIdentityOrigin,
            verifiedIdentityOrigin);
        await fixture.Db.SaveChangesAsync();
        var generatedTasks = await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId!.Value,
            "Aplicar nuevo permiso del Rol Laboral Cajero",
            internalOriginExecutionQueueItemId: origin.Id,
            affectedTechnicalPermissionIds: [permission.PublicId]);

        var applicationConnectorAccountRecipientId = await fixture.Db.ApplicationConnectorAccountRecipients
            .Where(x => x.AccountTechnicalConnection.AccountId == account.Id
                        && x.BusinessApplicationConnector.BusinessApplicationId == gestarApplicationId
                        && x.BusinessApplicationConnector.ConnectorId == permission.ConnectorId
                        && !x.IsDeleted
                        && x.Status == "Active")
            .Select(x => x.Id)
            .SingleAsync();
        Assert.True(generatedTasks > 0);
        var grantTask = await fixture.Db.AccessRemediationTasks.SingleAsync(x =>
            x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId
            && x.TechnicalPermissionId == permission.Id
            && x.RemediationType == "GovernedPermissionGrant");
        var identityTask = await fixture.Db.AccessRemediationTasks.SingleAsync(x =>
            x.AccountTechnicalConnectionId == grantTask.AccountTechnicalConnectionId
            && x.RemediationType == "GovernedAccountResolveOrLink");

        Assert.True(grantTask.IsAutomatic);
        Assert.Equal(0, grantTask.RequiredApprovalCount);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, grantTask.Status);
        Assert.True(identityTask.IsAutomatic);
        Assert.Equal(0, identityTask.RequiredApprovalCount);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, identityTask.Status);
        Assert.False(await fixture.Db.ExecutionQueueItems.AnyAsync(x =>
            x.JobType == ExecutionQueueTypes.AccessRemediationExecution
            && x.EntityId == grantTask.Id));
        var identityQueueItem = await fixture.Db.ExecutionQueueItems.SingleAsync(x =>
            x.JobType == ExecutionQueueTypes.AccessRemediationExecution
            && x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == identityTask.Id);
        Assert.Equal(40, identityQueueItem.PriorityWeight);
        Assert.Equal(1, await fixture.Db.ExecutionQueueItemResources.CountAsync(x =>
            x.ExecutionQueueItemId == identityQueueItem.Id
            && x.ResourceKey == $"accounttechnicalconnection:{identityTask.AccountTechnicalConnectionId}"));
        var originalGrantDecision = JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(
            grantTask.WorkerDispatchMetadataJson);
        Assert.NotNull(originalGrantDecision);
        Assert.Equal(WorkerDispatchGroups.TechnicalAccessChange, originalGrantDecision!.Group);
        Assert.Equal(WorkerDispatchModes.Manual, originalGrantDecision.Mode);
        Assert.Equal(WorkerDispatchStatuses.WaitingManual, originalGrantDecision.Status);
        var identityDecision = JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(
            identityTask.WorkerDispatchMetadataJson);
        Assert.NotNull(identityDecision);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, identityDecision!.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, identityDecision.Status);
        Assert.False(await fixture.Db.AccessRemediationTasks.AnyAsync(x =>
            x.PersonId == account.PersonId
            && x.TechnicalPermissionId.HasValue
            && x.TechnicalPermissionId != permission.Id));

        var automaticRemediation = await fixture.Db.SystemParameters.SingleAsync(x =>
            !x.IsDeleted && x.Key == WorkerDispatchParameterKeys.TechnicalAccessChange);
        automaticRemediation.Value = WorkerDispatchModes.AutomaticAfterApproval;
        await fixture.Db.SaveChangesAsync();

        await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId!.Value,
            "Verificar que el cambio de modo no despache tareas anteriores",
            internalOriginExecutionQueueItemId: anotherOrigin.Id,
            affectedTechnicalPermissionIds: [permission.PublicId]);

        Assert.Equal(AccessRemediationStatuses.PendingExecution, grantTask.Status);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, identityTask.Status);
        Assert.False(await fixture.Db.ExecutionQueueItems.AnyAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == grantTask.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution));
        Assert.Equal(1, await fixture.Db.ExecutionQueueItems.CountAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == identityTask.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution));
        var unchangedGrantDecision = JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(
            grantTask.WorkerDispatchMetadataJson);
        Assert.Equal(WorkerDispatchModes.Manual, unchangedGrantDecision!.Mode);

        await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId!.Value,
            "Repetir sincronización sin despacho retroactivo",
            internalOriginExecutionQueueItemId: anotherOrigin.Id,
            affectedTechnicalPermissionIds: [permission.PublicId]);
        foreach (var associatedTask in new[] { grantTask, identityTask })
        {
            var recordedOrigins = await fixture.Db.Set<AccessRemediationTaskOrigin>()
                .Where(x => x.AccessRemediationTaskId == associatedTask.Id)
                .Select(x => x.ExecutionQueueItemId).OrderBy(x => x).ToArrayAsync();
            Assert.Equal(new[] { origin.Id, anotherOrigin.Id }.OrderBy(x => x), recordedOrigins);
        }
        Assert.Empty(await fixture.Db.ExecutionQueueItems.Where(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == grantTask.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution).ToListAsync());
        Assert.Equal(1, await fixture.Db.ExecutionQueueItems.CountAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == identityTask.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution));

        identityQueueItem.Status = ExecutionQueueStatuses.Completed;
        identityQueueItem.FinishedAt = DateTimeOffset.UtcNow;
        var accountTechnicalConnection = await fixture.Db.AccountTechnicalConnections.SingleAsync(x =>
            x.Id == identityTask.AccountTechnicalConnectionId);
        accountTechnicalConnection.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.NotFound;
        accountTechnicalConnection.LastOperationStatus = "IdentityResolutionBlocked";
        accountTechnicalConnection.LastReconciledAt = DateTimeOffset.UtcNow;
        await fixture.Db.SaveChangesAsync();

        await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId!.Value,
            "Reconciliar una identidad ya conocida como inexistente",
            internalOriginExecutionQueueItemId: blockedIdentityOrigin.Id,
            affectedTechnicalPermissionIds: [permission.PublicId]);

        Assert.Equal(AccessRemediationStatuses.Failed, identityTask.Status);
        Assert.Contains("reintente manualmente", identityTask.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(AccessRemediationFailureCodes.IdentityNotFound, identityTask.ResultSummary, StringComparison.Ordinal);
        Assert.True(await fixture.Db.Set<AccessRemediationTaskOrigin>().AnyAsync(x =>
            x.ExecutionQueueItemId == blockedIdentityOrigin.Id
            && x.AccessRemediationTaskId == identityTask.Id));

        grantTask.Status = AccessRemediationStatuses.Cancelled;
        var permissionAssignment = await fixture.Db.AccountTechnicalPermissionAssignments.SingleAsync(x =>
            x.AccountId == account.Id
            && x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId
            && x.TechnicalPermissionId == permission.Id
            && !x.IsDeleted);
        permissionAssignment.ObservedState = TechnicalAccessAssignmentStates.Present;
        identityTask.Status = AccessRemediationStatuses.PendingExecution;
        identityTask.ErrorMessage = string.Empty;
        accountTechnicalConnection.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        accountTechnicalConnection.LastOperationStatus = "IdentityResolved";
        accountTechnicalConnection.LastReconciledAt = DateTimeOffset.UtcNow;
        await fixture.Db.SaveChangesAsync();

        await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId!.Value,
            "Reconciliar una identidad ya verificada",
            internalOriginExecutionQueueItemId: verifiedIdentityOrigin.Id,
            affectedTechnicalPermissionIds: [permission.PublicId]);

        Assert.Equal(AccessRemediationStatuses.Verified, identityTask.Status);
        Assert.Empty(identityTask.ErrorMessage);
        Assert.NotNull(identityTask.VerifiedAt);
        Assert.True(await fixture.Db.Set<AccessRemediationTaskOrigin>().AnyAsync(x =>
            x.ExecutionQueueItemId == verifiedIdentityOrigin.Id
            && x.AccessRemediationTaskId == identityTask.Id));
        Assert.False(await fixture.Db.AccessRemediationTasks.AnyAsync(x =>
            x.PersonId == account.PersonId
            && x.TechnicalPermissionId == permission.Id
            && x.Status == AccessRemediationStatuses.PendingExecution));

        permissionAssignment.ObservedState = TechnicalAccessAssignmentStates.Unknown;
        await fixture.Db.SaveChangesAsync();

        var commercialApplicationId = await fixture.Db.BusinessApplications
            .Where(x => x.Code == "SATAXIS-TEST-APP-COMM")
            .Select(x => x.Id)
            .SingleAsync();
        Assert.False(await fixture.Db.AccessRemediationTasks.AnyAsync(x =>
            x.PersonId == account.PersonId
            && x.BusinessApplicationId == commercialApplicationId
            && x.RemediationType == "GovernedPermissionGrant"));

        grantTask.Status = AccessRemediationStatuses.Cancelled;
        fixture.Db.AccessGovernancePolicies.Add(new AccessGovernancePolicy
        {
            Code = "PRUEBA-GOBIERNO-GESTAR",
            Name = "Aprobación gobernada de Gestar",
            TechnicalPermissionId = permission.Id,
            RequiredApprovalCount = 2,
            ApprovalLevels = await ScenarioGroupLevelsAsync(fixture.Db, 2),
            RequiresEvidence = true,
            AppliesToGrant = true,
            AppliesToRevoke = false,
            Status = "Active"
        });
        await fixture.Db.SaveChangesAsync();

        await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId!.Value,
            "Aplicar política efectiva al nuevo otorgamiento",
            affectedTechnicalPermissionIds: [permission.PublicId]);

        var governedGrantTask = await fixture.Db.AccessRemediationTasks.SingleAsync(x =>
            x.ApplicationConnectorAccountRecipientId == applicationConnectorAccountRecipientId
            && x.TechnicalPermissionId == permission.Id
            && x.RemediationType == "GovernedPermissionGrant"
            && x.Id != grantTask.Id);
        Assert.Equal(AccessRemediationStatuses.PendingApproval, governedGrantTask.Status);
        Assert.Equal(2, governedGrantTask.RequiredApprovalCount);
        Assert.True(governedGrantTask.RequiresJustification);
        Assert.True(governedGrantTask.RequiresEvidence);
        Assert.Equal("Aprobación gobernada de Gestar", governedGrantTask.EffectiveGovernancePolicyName);
        Assert.False(await fixture.Db.ExecutionQueueItems.AnyAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == governedGrantTask.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution));

        await service.SynchronizePolicyAccountsByInternalIdAsync(account.PersonId!.Value,
            "Conservar el permiso cuando otra fuente todavía lo requiere",
            removedTechnicalPermissionIds: [permission.PublicId],
            affectedTechnicalPermissionIds: [permission.PublicId]);
        Assert.False(await fixture.Db.AccessRemediationTasks.AnyAsync(x => x.AccountId == account.Id
            && x.TechnicalPermissionId == permission.Id && x.RemediationType == "GovernedPermissionRevoke"));

        var requirement = await fixture.Db.LaborRoleTechnicalPermissionRequirements.SingleAsync(x =>
            x.LaborRoleId == cajeroLaborRoleId && x.TechnicalPermissionId == permission.Id);
        fixture.Db.LaborRoleTechnicalPermissionRequirements.Remove(requirement);
        await fixture.Db.SaveChangesAsync();
        await service.SynchronizePolicyAccountsByInternalIdAsync(account.PersonId!.Value,
            "Comprobar permiso retirado aunque no exista observación local",
            removedTechnicalPermissionIds: [permission.PublicId],
            affectedTechnicalPermissionIds: [permission.PublicId]);
        var revokeTask = await fixture.Db.AccessRemediationTasks.SingleAsync(x => x.AccountId == account.Id
            && x.TechnicalPermissionId == permission.Id && x.RemediationType == "GovernedPermissionRevoke");
        Assert.NotEqual(AccessRemediationStatuses.Verified, revokeTask.Status);
        Assert.False(await fixture.Db.AccountTechnicalPermissionAssignments.AnyAsync(x => x.AccountId == account.Id
            && x.TechnicalPermissionId == permission.Id && x.ObservedState == TechnicalAccessAssignmentStates.Present));
        await service.SynchronizePolicyAccountsByInternalIdAsync(account.PersonId!.Value,
            "Reanudar la generación sin duplicar el candidato",
            removedTechnicalPermissionIds: [permission.PublicId],
            affectedTechnicalPermissionIds: [permission.PublicId]);
        Assert.Equal(1, await fixture.Db.AccessRemediationTasks.CountAsync(x => x.AccountId == account.Id
            && x.TechnicalPermissionId == permission.Id && x.RemediationType == "GovernedPermissionRevoke"));

        fixture.Db.SystemParameters.Add(Parameter(
            "AccessModelChange.ReconcileAllAccessForAffectedPersons",
            "true"));
        await fixture.Db.SaveChangesAsync();
        var beforeLegacyParameterRetry = await fixture.Db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
        await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId!.Value,
            "Verificar que un parámetro anterior no amplía el cambio puntual",
            affectedTechnicalPermissionIds: [permission.PublicId]);
        Assert.False(await fixture.Db.AccessRemediationTasks.AnyAsync(x => !beforeLegacyParameterRetry.Contains(x.Id)));
    }

    [Fact]
    public async Task PolicySynchronizationDoesNotInferARecipientFromTheSoleAccountOnTheSamePlatform()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar que la Plataforma no seleccione una Cuenta para otro TechnicalConnection");

        var account = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var cajeroLaborRoleId = await fixture.Db.LaborRoles
            .Where(x => x.Code == "RLAB_CAJERO")
            .Select(x => x.Id)
            .SingleAsync();
        var templatePermission = await fixture.Db.TechnicalPermissions
            .SingleAsync(x => x.Code == TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix + "Rol_Gerente");
        var suffix = Guid.NewGuid().ToString("N");
        var technicalConnection = new TechnicalConnection
        {
            PublicId = Guid.NewGuid(),
            Code = $"TC-SIN-INFERENCIA-{suffix}",
            Name = "Conexión técnica independiente para prueba",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
            TechnicalPlatformId = account.TechnicalPlatformId,
            Status = "Active"
        };
        fixture.Db.TechnicalConnections.Add(technicalConnection);
        await fixture.Db.SaveChangesAsync();

        var connector = new Connector
        {
            PublicId = Guid.NewGuid(),
            Code = $"CONN-SIN-INFERENCIA-{suffix}",
            Name = "Conector independiente para prueba",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };
        fixture.Db.Connectors.Add(connector);
        await fixture.Db.SaveChangesAsync();

        var relation = new BusinessApplicationConnector
        {
            BusinessApplicationId = templatePermission.BusinessApplicationId,
            ConnectorId = connector.Id,
        };
        var permission = new TechnicalPermission
        {
            PublicId = Guid.NewGuid(),
            Code = $"PERM-SIN-INFERENCIA-{suffix}",
            Name = "Permiso que no debe inferir Cuenta",
            BusinessApplicationId = templatePermission.BusinessApplicationId,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = templatePermission.TechnicalAccessResourceId,
            Action = templatePermission.Action,
            Status = "Active"
        };
        fixture.Db.AddRange(relation, permission);
        await fixture.Db.SaveChangesAsync();
        fixture.Db.LaborRoleTechnicalPermissionRequirements.Add(new LaborRoleTechnicalPermissionRequirement
        {
            LaborRoleId = cajeroLaborRoleId,
            TechnicalPermissionId = permission.Id
        });
        await fixture.Db.SaveChangesAsync();

        var accountTechnicalConnectionCount = await fixture.Db.AccountTechnicalConnections.CountAsync();
        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());

        var generatedTasks = await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId!.Value,
            "Detectar el receptor faltante sin inferir por Plataforma",
            affectedTechnicalPermissionIds: [permission.PublicId]);
        await service.SynchronizePolicyAccountsByInternalIdAsync(
            account.PersonId.Value,
            "Repetir la detección sin duplicar la incidencia",
            affectedTechnicalPermissionIds: [permission.PublicId]);

        Assert.Equal(0, generatedTasks);
        Assert.Equal(accountTechnicalConnectionCount, await fixture.Db.AccountTechnicalConnections.CountAsync());
        Assert.False(await fixture.Db.AccountTechnicalConnections.AnyAsync(x =>
            !x.IsDeleted
            && x.AccountId == account.Id
            && x.TechnicalConnectionId == technicalConnection.Id));
        Assert.False(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            !x.IsDeleted
            && x.PersonId == account.PersonId
            && x.BusinessApplicationConnectorId == relation.Id));
        Assert.False(await fixture.Db.AccessRemediationTasks.AnyAsync(x =>
            x.PersonId == account.PersonId
            && x.ConnectorId == connector.Id));
        var deviations = await fixture.Db.AccessDeviations
            .Where(x => !x.IsDeleted
                        && x.PersonId == account.PersonId
                        && x.BusinessApplicationConnectorId == relation.Id
                        && x.DeviationType == AccessDeviationTypes.MissingRecipientAccount
                        && x.Status == AccessDeviationStatuses.Open)
            .ToListAsync();
        Assert.Single(deviations);
        var origins = await fixture.Db.ExecutionQueueItems
            .Where(x => x.RequestSource == "SATAxis.ReconciliacionAcotada" && x.EntityId == account.PersonId)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, origins.Count);
        Assert.All(origins, origin =>
        {
            Assert.Equal(ExecutionQueueStatuses.Failed, origin.Status);
            Assert.Equal(0, origin.ProgressPercent);
            Assert.Equal(0, origin.ProgressCurrent);
            Assert.Equal(1, origin.ProgressTotal);
            Assert.NotNull(origin.FinishedAt);
            Assert.Equal(origin.FinishedAt, origin.LastProgressAt);
            Assert.Contains("necesita atención", origin.ProgressMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(origin.ProgressMessage, origin.ErrorMessage);
            Assert.NotNull(PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson));
            using var result = JsonDocument.Parse(origin.ResultJson);
            Assert.False(result.RootElement.GetProperty("success").GetBoolean());
            var reconciliation = result.RootElement.GetProperty("reconciliation");
            Assert.Equal("NeedsAttention", reconciliation.GetProperty("Outcome").GetString());
            Assert.Equal(1, reconciliation.GetProperty("MissingRecipients").GetInt32());
            var incident = Assert.Single(reconciliation.GetProperty("Deviations").EnumerateArray().ToArray());
            Assert.Equal(deviations[0].PublicId, incident.GetProperty("DeviationId").GetGuid());
            Assert.Equal(deviations[0].DeviationNumber, incident.GetProperty("DeviationNumber").GetString());
        });
        Assert.False(await fixture.Db.ExecutionQueueItems.BlockingModelOperations()
            .AnyAsync(x => x.Id == origins[0].Id || x.Id == origins[1].Id));
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Inactive")]
    public async Task ApplicationConnectorAccountRecipientBatchIsRejectedWhenAnotherAccountAlreadyReceivesTheApplicationConnector(
        string currentAccountStatus)
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar unicidad de Aplicaciones entre Cuentas");

        var currentAccount = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var currentPerson = await fixture.Db.Persons
            .SingleAsync(person => person.Id == currentAccount.PersonId);
        var currentLink = await fixture.Db.ApplicationConnectorAccountRecipients
            .Include(x => x.AccountTechnicalConnection)
            .Include(x => x.BusinessApplicationConnector)
            .Where(x => x.AccountTechnicalConnection.AccountId == currentAccount.Id && !x.IsDeleted && x.Status == "Active")
            .OrderBy(x => x.Id)
            .FirstAsync();
        var competingAccount = new Account
        {
            PersonId = currentAccount.PersonId,
            TechnicalPlatformId = currentAccount.TechnicalPlatformId,
            Username = "talvarez.alternativa",
            AccountType = "Named",
            Source = "Manual SATAxis",
            Status = "Active"
        };
        competingAccount.NormalizeUsername();
        fixture.Db.Accounts.Add(competingAccount);
        if (fixture.Db.Database.IsInMemory())
            competingAccount.RowVersion = SATAxis.Application.Common.LogicalResourceVersion.Encode(1);
        currentAccount.Status = currentAccountStatus;
        await fixture.Db.SaveChangesAsync();

        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());
        var businessApplication = await fixture.Db.BusinessApplications
            .SingleAsync(application => application.Id == currentLink.BusinessApplicationConnector.BusinessApplicationId);
        var connector = await fixture.Db.Connectors
            .SingleAsync(item => item.Id == currentLink.BusinessApplicationConnector.ConnectorId);

        var response = await service.AddConnectorAsync(
            currentPerson.PublicId,
            competingAccount.PublicId,
            new AddPersonAccountConnectorRequest(
                connector.PublicId,
                "Validar que una vinculación Aplicación-Conector tenga una única Cuenta receptora"));

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        Assert.Equal("El Conector no tiene Aplicaciones pendientes con acceso esperado para esta Cuenta.",
            JsonSerializer.SerializeToElement(response.Value).GetProperty("message").GetString());
        Assert.True(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.Id == currentLink.Id && x.AccountTechnicalConnection.AccountId == currentAccount.Id
            && !x.IsDeleted && x.Status == "Active"));
        Assert.False(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.AccountTechnicalConnection.AccountId == competingAccount.Id
            && x.BusinessApplicationConnectorId == currentLink.BusinessApplicationConnectorId
            && !x.IsDeleted));
    }

    [Fact]
    public async Task ApplicationConnectorAccountRecipientRejectsAccountOwnedByAnotherPerson()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar pertenencia de la Cuenta receptora a la Persona");

        var currentAccount = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var currentPerson = await fixture.Db.Persons
            .SingleAsync(x => x.Id == currentAccount.PersonId);
        var currentLink = await fixture.Db.ApplicationConnectorAccountRecipients
            .Include(x => x.BusinessApplicationConnector)
            .Where(x => x.AccountTechnicalConnection.AccountId == currentAccount.Id && !x.IsDeleted && x.Status == "Active")
            .OrderBy(x => x.Id)
            .FirstAsync();
        var foreignAccount = await fixture.Db.Accounts
            .Where(x => !x.IsDeleted && x.PersonId != currentPerson.Id && x.Status == "Active")
            .OrderBy(x => x.Id)
            .FirstAsync();
        var foreignOwnerId = foreignAccount.PersonId;
        var businessApplication = await fixture.Db.BusinessApplications
            .SingleAsync(x => x.Id == currentLink.BusinessApplicationConnector.BusinessApplicationId);
        var connector = await fixture.Db.Connectors
            .SingleAsync(x => x.Id == currentLink.BusinessApplicationConnector.ConnectorId);
        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());

        var response = await service.AddConnectorAsync(
            currentPerson.PublicId,
            foreignAccount.PublicId,
            new AddPersonAccountConnectorRequest(
                connector.PublicId,
                "Comprobar que la Cuenta receptora pertenezca a la Persona"));

        Assert.Equal(UseCaseHttpStatus.NotFound, response.Status);
        Assert.Equal("No se encontró la Cuenta de la Identidad.",
            JsonSerializer.SerializeToElement(response.Value).GetProperty("message").GetString());
        Assert.Equal(foreignOwnerId, (await fixture.Db.Accounts.SingleAsync(x => x.Id == foreignAccount.Id)).PersonId);
        Assert.False(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.PersonId == currentPerson.Id
            && x.AccountTechnicalConnection.AccountId == foreignAccount.Id
            && !x.IsDeleted));
    }

    [Fact]
    public async Task ApplicationConnectorAccountRecipientRejectsConnectorFromAnotherTechnicalPlatform()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar Plataforma de la Cuenta receptora");

        var account = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var person = await fixture.Db.Persons
            .SingleAsync(x => x.Id == account.PersonId);
        if (fixture.Db.Database.IsInMemory())
        {
            account.RowVersion = SATAxis.Application.Common.LogicalResourceVersion.Encode(1);
            await fixture.Db.SaveChangesAsync();
        }
        var incompatibleTarget = await (
            from relation in fixture.Db.BusinessApplicationConnectors
            join application in fixture.Db.BusinessApplications on relation.BusinessApplicationId equals application.Id
            join connector in fixture.Db.Connectors on relation.ConnectorId equals connector.Id
            join technicalConnection in fixture.Db.TechnicalConnections on connector.TechnicalConnectionId equals technicalConnection.Id
            where !relation.IsDeleted && !application.IsDeleted && !connector.IsDeleted
                   && application.Status == "Active" && connector.Status == "Active"
                  && technicalConnection.TechnicalPlatformId != account.TechnicalPlatformId
            orderby relation.Id
            select new { ApplicationPublicId = application.PublicId, ConnectorPublicId = connector.PublicId, connector.TechnicalConnectionId })
            .FirstAsync();
        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());

        var response = await service.AddConnectorAsync(
            person.PublicId,
            account.PublicId,
            new AddPersonAccountConnectorRequest(
                incompatibleTarget.ConnectorPublicId,
                "Comprobar que el Conector pertenezca a la Plataforma de la Cuenta"));

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        Assert.Equal("El Conector no tiene Aplicaciones pendientes con acceso esperado para esta Cuenta.",
            JsonSerializer.SerializeToElement(response.Value).GetProperty("message").GetString());
        Assert.False(await fixture.Db.AccountTechnicalConnections.AnyAsync(x =>
            x.AccountId == account.Id
            && x.TechnicalConnectionId == incompatibleTarget.TechnicalConnectionId
            && !x.IsDeleted));
    }

    [Fact]
    public async Task PolicySynchronizationDoesNotReplaceAnInactiveSelectedRecipientAccount()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar selección persistente de Cuenta receptora");

        var selectedAccount = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var selectedLink = await RecipientWithExpectedPermissionAsync(fixture.Db, selectedAccount);
        var competingAccount = new Account
        {
            PersonId = selectedAccount.PersonId,
            TechnicalPlatformId = selectedAccount.TechnicalPlatformId,
            Username = "talvarez.alternativa",
            AccountType = "Named",
            Source = "Manual SATAxis",
            Status = "Active"
        };
        competingAccount.NormalizeUsername();
        selectedAccount.Status = "Inactive";
        fixture.Db.Accounts.Add(competingAccount);
        await fixture.Db.SaveChangesAsync();

        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());

        await service.SynchronizePolicyAccountsByInternalIdAsync(
            selectedAccount.PersonId!.Value,
            "Validar que una Cuenta inactiva no cambie automáticamente el receptor");

        Assert.False(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.BusinessApplicationConnectorId == selectedLink.BusinessApplicationConnectorId
            && x.AccountTechnicalConnection.AccountId == competingAccount.Id
            && !x.IsDeleted));
        var deviation = await fixture.Db.AccessDeviations.SingleAsync(x =>
            x.PersonId == selectedAccount.PersonId
            && x.BusinessApplicationConnectorId == selectedLink.BusinessApplicationConnectorId
            && x.DeviationType == AccessDeviationTypes.MissingRecipientAccount
            && x.Status == AccessDeviationStatuses.Open);
        var connectorTechnicalPlatformId = await fixture.Db.Connectors
            .Where(x => x.Id == selectedLink.BusinessApplicationConnector.ConnectorId)
            .Select(x => x.TechnicalConnection.TechnicalPlatformId)
            .SingleAsync();
        Assert.Equal(selectedLink.BusinessApplicationConnector.BusinessApplicationId, deviation.BusinessApplicationId);
        Assert.Equal(connectorTechnicalPlatformId, deviation.TechnicalPlatformId);
        Assert.Null(deviation.AccountId);
    }

    [Fact]
    public async Task RecipientAccountIncidentCanBeResolvedBySelectingACompatibleAccount()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Resolver incidencia mediante selección de Cuenta receptora");

        var currentAccount = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var currentLink = await RecipientWithExpectedPermissionAsync(fixture.Db, currentAccount);
        currentLink.Status = "Inactive";
        currentLink.IsDeleted = true;
        currentLink.DeletedAt = DateTimeOffset.UtcNow;

        var selectedAccount = new Account
        {
            PersonId = currentAccount.PersonId,
            TechnicalPlatformId = currentAccount.TechnicalPlatformId,
            Username = "talvarez.seleccionada",
            AccountType = "Named",
            Source = "Manual SATAxis",
            Status = "Active"
        };
        selectedAccount.NormalizeUsername();
        fixture.Db.Accounts.Add(selectedAccount);

        var deviation = new AccessDeviation
        {
            DeviationNumber = $"CTA-REC-{currentAccount.PersonId}-{currentLink.BusinessApplicationConnectorId}-SIN",
            DeviationType = AccessDeviationTypes.MissingRecipientAccount,
            Status = AccessDeviationStatuses.Open,
            Severity = "Medium",
            PersonId = currentAccount.PersonId,
            TechnicalPlatformId = currentAccount.TechnicalPlatformId,
            BusinessApplicationId = currentLink.BusinessApplicationConnector.BusinessApplicationId,
            BusinessApplicationConnectorId = currentLink.BusinessApplicationConnectorId,
            Description = "Prueba de selección desde incidencia"
        };
        fixture.Db.AccessDeviations.Add(deviation);
        await fixture.Db.SaveChangesAsync();
        if (fixture.Db.Database.IsInMemory()) deviation.RowVersion = SATAxis.Application.Common.LogicalResourceVersion.Encode(1);
        fixture.Db.Add(new AccountTechnicalConnection { AccountId = selectedAccount.Id,
            ConnectorId = currentLink.BusinessApplicationConnector.ConnectorId,
            TechnicalConnectionId = currentLink.AccountTechnicalConnection.TechnicalConnectionId });
        await fixture.Db.SaveChangesAsync();
        await ConfigureImmediateAccountRecipientsAsync(fixture.Db, selectedAccount.Id);

        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());

        var response = await service.ResolveRecipientAccountDeviationAsync(
            deviation.PublicId,
            new ResolveRecipientAccountDeviationRequest(
                selectedAccount.PublicId,
                "Seleccionar la Cuenta compatible desde la incidencia") { RowVersion = deviation.RowVersion.ToArray() });

        Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        Assert.True(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.PersonId == currentAccount.PersonId
            && x.BusinessApplicationConnectorId == currentLink.BusinessApplicationConnectorId
            && x.AccountTechnicalConnection.AccountId == selectedAccount.Id
            && x.SelectionSource == ApplicationConnectorAccountRecipientSelectionSources.IncidentResolution
            && !x.IsDeleted
            && x.Status == "Active"));
        var resolvedDeviation = await fixture.Db.AccessDeviations
            .IgnoreQueryFilters()
            .SingleAsync(x => x.Id == deviation.Id);
        Assert.Equal(AccessDeviationStatuses.Closed, resolvedDeviation.Status);
        Assert.Equal(selectedAccount.Id, resolvedDeviation.AccountId);
    }

    [Fact]
    public async Task RecipientAccountIncidentCanBeResolvedFromThePersonAccount()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Resolver incidencia desde la Cuenta de la Persona");

        var currentAccount = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var currentPerson = await fixture.Db.Persons
            .SingleAsync(x => x.Id == currentAccount.PersonId);
        var currentLink = await RecipientWithExpectedPermissionAsync(fixture.Db, currentAccount);
        var businessApplication = await fixture.Db.BusinessApplications
            .SingleAsync(x => x.Id == currentLink.BusinessApplicationConnector.BusinessApplicationId);
        var connector = await fixture.Db.Connectors
            .SingleAsync(x => x.Id == currentLink.BusinessApplicationConnector.ConnectorId);
        currentLink.Status = "Inactive";
        currentLink.IsDeleted = true;
        currentLink.DeletedAt = DateTimeOffset.UtcNow;
        var deviation = new AccessDeviation
        {
            DeviationNumber = $"CTA-REC-{currentAccount.PersonId}-{currentLink.BusinessApplicationConnectorId}-MULTIPLE",
            DeviationType = AccessDeviationTypes.AmbiguousRecipientAccount,
            Status = AccessDeviationStatuses.Open,
            Severity = "Medium",
            PersonId = currentAccount.PersonId,
            TechnicalPlatformId = currentAccount.TechnicalPlatformId,
            BusinessApplicationId = businessApplication.Id,
            BusinessApplicationConnectorId = currentLink.BusinessApplicationConnectorId,
            Description = "Prueba de selección desde la ficha de la Persona"
        };
        fixture.Db.AccessDeviations.Add(deviation);
        await fixture.Db.SaveChangesAsync();
        await ConfigureImmediateAccountRecipientsAsync(fixture.Db, currentAccount.Id);

        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());

        var response = await service.AddConnectorAsync(
            currentPerson.PublicId,
            currentAccount.PublicId,
            new AddPersonAccountConnectorRequest(
                connector.PublicId,
                "Seleccionar la Cuenta compatible desde la ficha de la Persona"));

        Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        Assert.True(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.PersonId == currentAccount.PersonId
            && x.BusinessApplicationConnectorId == currentLink.BusinessApplicationConnectorId
            && x.AccountTechnicalConnection.AccountId == currentAccount.Id
            && x.SelectionSource == ApplicationConnectorAccountRecipientSelectionSources.Manual
            && !x.IsDeleted
            && x.Status == "Active"));
        var resolvedDeviation = await fixture.Db.AccessDeviations
            .IgnoreQueryFilters()
            .SingleAsync(x => x.Id == deviation.Id);
        Assert.Equal(AccessDeviationStatuses.Closed, resolvedDeviation.Status);
        Assert.Equal(currentAccount.Id, resolvedDeviation.AccountId);
        Assert.Contains("ficha de la Persona", resolvedDeviation.ResolutionNotes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreatingRecipientAccountClosesThePreviousMissingRecipientIncident()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Cerrar incidencia al crear la Cuenta receptora");

        var currentAccount = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var currentPerson = await fixture.Db.Persons
            .SingleAsync(x => x.Id == currentAccount.PersonId);
        var currentLink = await RecipientWithExpectedPermissionAsync(fixture.Db, currentAccount);
        currentLink.Status = "Inactive";
        currentLink.IsDeleted = true;
        currentLink.DeletedAt = DateTimeOffset.UtcNow;

        var businessApplication = await fixture.Db.BusinessApplications
            .SingleAsync(x => x.Id == currentLink.BusinessApplicationConnector.BusinessApplicationId);
        var connector = await fixture.Db.Connectors
            .SingleAsync(x => x.Id == currentLink.BusinessApplicationConnector.ConnectorId);
        var technicalPlatform = await fixture.Db.TechnicalPlatforms
            .SingleAsync(x => x.Id == currentAccount.TechnicalPlatformId);
        var deviation = new AccessDeviation
        {
            DeviationNumber = $"CTA-REC-{currentPerson.Id}-{currentLink.BusinessApplicationConnectorId}-SIN",
            DeviationType = AccessDeviationTypes.MissingRecipientAccount,
            Status = AccessDeviationStatuses.Open,
            Severity = "Medium",
            PersonId = currentPerson.Id,
            TechnicalPlatformId = technicalPlatform.Id,
            BusinessApplicationId = businessApplication.Id,
            BusinessApplicationConnectorId = currentLink.BusinessApplicationConnectorId,
            Description = "Prueba de cierre durante el alta integral"
        };
        fixture.Db.AccessDeviations.Add(deviation);
        await fixture.Db.SaveChangesAsync();

        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());
        await ConfigureImmediateAccountCreationAsync(fixture.Db);
        var response = await service.CreateAccountsByConnectorAsync(
            currentPerson.PublicId,
            new CreatePersonAccountsByConnectorRequest(
                "talvarez.alta-gobernada",
                currentAccount.Domain,
                connector.PublicId,
                Replicate: false,
                [new CreatePersonAccountConnectorDecisionRequest(
                    connector.PublicId,
                    PersonAccountConnectorDecisionActions.Create)],
                IsPrivileged: false,
                Notes: null,
                Reason: "Crear la Cuenta receptora y cerrar la incidencia previa"));

        Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        var createdAccount = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez.alta-gobernada");
        var resolvedDeviation = await fixture.Db.AccessDeviations
            .IgnoreQueryFilters()
            .SingleAsync(x => x.Id == deviation.Id);
        Assert.Equal(AccessDeviationStatuses.Closed, resolvedDeviation.Status);
        Assert.Equal(createdAccount.Id, resolvedDeviation.AccountId);
        Assert.Equal(
            "La Cuenta receptora fue asociada durante el alta gobernada de Cuenta.",
            resolvedDeviation.ResolutionNotes);
        Assert.True(await fixture.Db.AccessRemediationTasks.AsNoTracking().AnyAsync(x =>
            x.AccountId == createdAccount.Id
            && x.RemediationType == "GovernedAccountResolveOrLink"
            && x.AccountTechnicalConnectionId.HasValue));
    }

    [Fact]
    public async Task PersonCanUseTwoAccountsForDifferentApplicationsOnTheSameConnector()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar múltiples Cuentas por Plataforma con destinos distintos");

        var currentAccount = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var currentPerson = await fixture.Db.Persons
            .SingleAsync(person => person.Id == currentAccount.PersonId);
        var movedLink = await RecipientWithExpectedPermissionAsync(fixture.Db, currentAccount);
        movedLink.Status = "Inactive";
        movedLink.IsDeleted = true;
        movedLink.DeletedAt = DateTimeOffset.UtcNow;

        var secondAccount = new Account
        {
            PersonId = currentAccount.PersonId,
            TechnicalPlatformId = currentAccount.TechnicalPlatformId,
            Username = "talvarez.alternativa",
            AccountType = "Named",
            Source = "Manual SATAxis",
            Status = "Active"
        };
        secondAccount.NormalizeUsername();
        fixture.Db.Accounts.Add(secondAccount);
        await fixture.Db.SaveChangesAsync();

        var businessApplication = await fixture.Db.BusinessApplications
            .SingleAsync(application => application.Id == movedLink.BusinessApplicationConnector.BusinessApplicationId);
        var connector = await fixture.Db.Connectors
            .SingleAsync(item => item.Id == movedLink.BusinessApplicationConnector.ConnectorId);
        fixture.Db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
        {
            AccountId = secondAccount.Id,
            ConnectorId = connector.Id,
            TechnicalConnectionId = connector.TechnicalConnectionId,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
            Source = "Prueba de múltiples Cuentas por Plataforma"
        });
        await fixture.Db.SaveChangesAsync();
        var movedBusinessApplicationConnectorId = movedLink.BusinessApplicationConnectorId;
        await ConfigureImmediateAccountRecipientsAsync(fixture.Db, secondAccount.Id);
        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());
        var response = await service.AddConnectorAsync(
            currentPerson.PublicId,
            secondAccount.PublicId,
            new AddPersonAccountConnectorRequest(
                connector.PublicId,
                "Mover un destino exacto a otra Cuenta de la misma Plataforma"));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var saved = Assert.IsType<AccountModelSaveResponse>(response.Value);
        Assert.True(saved.Changed);
        Assert.Null(saved.Task);
        Assert.True(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.AccountTechnicalConnection.AccountId == secondAccount.Id
            && x.BusinessApplicationConnectorId == movedBusinessApplicationConnectorId
            && !x.IsDeleted
            && x.Status == "Active"));
        Assert.True(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.AccountTechnicalConnection.AccountId == currentAccount.Id
            && x.BusinessApplicationConnectorId != movedBusinessApplicationConnectorId
            && !x.IsDeleted
            && x.Status == "Active"));
    }

    [Fact]
    public async Task AccountCanAddANewConnectorWithAllItsExpectedApplications()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Agregar un Conector nuevo completo a una Cuenta");
        var scenario = await PrepareAccountReplicationScenarioAsync(fixture, allowReuse: false);
        var account = await fixture.Db.Accounts
            .SingleAsync(x => x.PersonId == scenario.Person.Id && x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        await ConfigureImmediateAccountRecipientsAsync(fixture.Db, account.Id);
        var expectedApplicationIds = scenario.Workspace.ExpectedAccess
            .Where(x => x.ConnectorId == scenario.SecondConnectorId)
            .Select(x => x.BusinessApplicationId)
            .Distinct()
            .ToArray();

        var response = await scenario.Service.AddConnectorAsync(
            scenario.Person.PublicId,
            account.PublicId,
            new AddPersonAccountConnectorRequest(
                scenario.SecondConnectorId,
                "Agregar todas las Aplicaciones esperadas del Conector"));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var linkedApplicationIds = await (
            from link in fixture.Db.ApplicationConnectorAccountRecipients
            join relation in fixture.Db.BusinessApplicationConnectors
                on link.BusinessApplicationConnectorId equals relation.Id
            join connector in fixture.Db.Connectors on relation.ConnectorId equals connector.Id
            join application in fixture.Db.BusinessApplications on relation.BusinessApplicationId equals application.Id
            join accountConnection in fixture.Db.AccountTechnicalConnections
                on link.AccountTechnicalConnectionId equals accountConnection.Id
            where !link.IsDeleted
                  && link.Status == "Active"
                  && connector.PublicId == scenario.SecondConnectorId
                  && accountConnection.AccountId == account.Id
            select application.PublicId)
            .Distinct()
            .ToArrayAsync();
        Assert.Equal(expectedApplicationIds.OrderBy(x => x), linkedApplicationIds.OrderBy(x => x));
    }

    [Fact, Trait("Category", "ExtendedScenario")]
    public async Task ReplicationWithReuseDisabledCreatesOneAccountForEachIncludedConnectorAndAllowsOmissions()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Crear una Cuenta por Conector incluido en la réplica");
        var scenario = await PrepareAccountReplicationScenarioAsync(fixture, allowReuse: false);
        var selectedConnectorIds = new HashSet<Guid> { scenario.FirstConnectorId, scenario.SecondConnectorId };
        var decisions = scenario.Workspace.ExpectedAccess
            .Select(x => x.ConnectorId)
            .Distinct()
            .Select(connectorId => new CreatePersonAccountConnectorDecisionRequest(
                connectorId,
                selectedConnectorIds.Contains(connectorId)
                    ? PersonAccountConnectorDecisionActions.Create
                    : PersonAccountConnectorDecisionActions.Omit))
            .ToArray();

        var response = await scenario.Service.CreateAccountsByConnectorAsync(
            scenario.Person.PublicId,
            new CreatePersonAccountsByConnectorRequest(
                "talvarez.replica-individual",
                "CORP",
                scenario.FirstConnectorId,
                Replicate: true,
                decisions,
                IsPrivileged: false,
                Notes: null,
                Reason: "Validar una Cuenta nueva por cada Conector incluido"));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var createdAccounts = await fixture.Db.Accounts
            .Where(x => !x.IsDeleted && x.Username == "talvarez.replica-individual")
            .ToArrayAsync();
        Assert.Equal(2, createdAccounts.Length);
        Assert.Equal(2, await fixture.Db.AccountTechnicalConnections.CountAsync(x =>
            !x.IsDeleted && createdAccounts.Select(account => account.Id).Contains(x.AccountId)));
    }

    [Fact]
    public async Task ReplicationRejectsUseFirstWhenTheConfigurationIsDisabled()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Bloquear reutilización de Cuenta al replicar");
        var scenario = await PrepareAccountReplicationScenarioAsync(fixture, allowReuse: false);
        var decisions = scenario.Workspace.ExpectedAccess
            .Select(x => x.ConnectorId)
            .Distinct()
            .Select(connectorId => new CreatePersonAccountConnectorDecisionRequest(
                connectorId,
                connectorId == scenario.FirstConnectorId
                    ? PersonAccountConnectorDecisionActions.Create
                    : connectorId == scenario.SecondConnectorId
                        ? PersonAccountConnectorDecisionActions.UseFirst
                        : PersonAccountConnectorDecisionActions.Omit))
            .ToArray();

        var response = await scenario.Service.CreateAccountsByConnectorAsync(
            scenario.Person.PublicId,
            new CreatePersonAccountsByConnectorRequest(
                "talvarez.replica-bloqueada",
                "CORP",
                scenario.FirstConnectorId,
                Replicate: true,
                decisions,
                IsPrivileged: false,
                Notes: null,
                Reason: "Validar el bloqueo de reutilización"));

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        Assert.False(await fixture.Db.Accounts.AnyAsync(x => x.Username == "talvarez.replica-bloqueada"));
    }

    [Fact]
    public async Task ReplicationCanReuseTheFirstAccountWhenTheConfigurationIsEnabled()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Reutilizar la primera Cuenta al replicar");
        var scenario = await PrepareAccountReplicationScenarioAsync(fixture, allowReuse: true);
        var decisions = scenario.Workspace.ExpectedAccess
            .Select(x => x.ConnectorId)
            .Distinct()
            .Select(connectorId => new CreatePersonAccountConnectorDecisionRequest(
                connectorId,
                connectorId == scenario.FirstConnectorId
                    ? PersonAccountConnectorDecisionActions.Create
                    : connectorId == scenario.SecondConnectorId
                        ? PersonAccountConnectorDecisionActions.UseFirst
                        : PersonAccountConnectorDecisionActions.Omit))
            .ToArray();

        var response = await scenario.Service.CreateAccountsByConnectorAsync(
            scenario.Person.PublicId,
            new CreatePersonAccountsByConnectorRequest(
                "talvarez.replica-reutilizada",
                "CORP",
                scenario.FirstConnectorId,
                Replicate: true,
                decisions,
                IsPrivileged: false,
                Notes: null,
                Reason: "Validar la reutilización autorizada de la primera Cuenta"));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var createdAccount = await fixture.Db.Accounts
            .SingleAsync(x => !x.IsDeleted && x.Username == "talvarez.replica-reutilizada");
        Assert.Equal(2, await (
            from link in fixture.Db.ApplicationConnectorAccountRecipients
            join accountConnection in fixture.Db.AccountTechnicalConnections on link.AccountTechnicalConnectionId equals accountConnection.Id
            join applicationConnector in fixture.Db.BusinessApplicationConnectors on link.BusinessApplicationConnectorId equals applicationConnector.Id
            join connector in fixture.Db.Connectors on applicationConnector.ConnectorId equals connector.Id
            where !link.IsDeleted
                  && accountConnection.AccountId == createdAccount.Id
                  && new[] { scenario.FirstConnectorId, scenario.SecondConnectorId }.Contains(connector.PublicId)
            select connector.PublicId).Distinct().CountAsync());
    }

    [Fact]
    public async Task FirstReplicationRowAlwaysCreatesANewAccount()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Mantener la primera fila como alta de Cuenta");
        var scenario = await PrepareAccountReplicationScenarioAsync(fixture, allowReuse: true);
        var decisions = scenario.Workspace.ExpectedAccess
            .Select(x => x.ConnectorId)
            .Distinct()
            .Select(connectorId => new CreatePersonAccountConnectorDecisionRequest(
                connectorId,
                connectorId == scenario.FirstConnectorId
                    ? PersonAccountConnectorDecisionActions.UseFirst
                    : PersonAccountConnectorDecisionActions.Omit))
            .ToArray();

        var response = await scenario.Service.CreateAccountsByConnectorAsync(
            scenario.Person.PublicId,
            new CreatePersonAccountsByConnectorRequest(
                "talvarez.primera-reutilizada",
                "CORP",
                scenario.FirstConnectorId,
                Replicate: true,
                decisions,
                IsPrivileged: false,
                Notes: null,
                Reason: "Validar que la primera fila siempre crea una Cuenta"));

        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        Assert.False(await fixture.Db.Accounts.AnyAsync(x => x.Username == "talvarez.primera-reutilizada"));
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task InitialSqlSchemaRejectsTwoAccountsForTheSameResolvedExternalIdentity()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = "localhost",
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;

        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            await fixture.TestData.LoadAsync("Validar identidad externa única de Cuenta");
            var accountConnections = await fixture.Db.AccountTechnicalConnections
                .Where(x => !x.IsDeleted)
                .OrderBy(x => x.Id)
                .ToArrayAsync();
            var duplicateCandidates = accountConnections
                .GroupBy(x => x.ConnectorId)
                .First(group => group.Count() >= 2)
                .Take(2)
                .ToArray();
            foreach (var candidate in duplicateCandidates)
            {
                candidate.ExternalScope = "sql-test-scope";
                candidate.ExternalAccountIdType = "ExternalId";
                candidate.ExternalAccountId = "sql-test-external-account";
            }

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Db.SaveChangesAsync());
            var updateFailure = Assert.IsType<DbUpdateException>(failure.InnerException);
            var sqlFailure = Assert.IsType<Microsoft.Data.SqlClient.SqlException>(updateFailure.InnerException);
            Assert.Contains(sqlFailure.Number, new[] { 2601, 2627 });
            Assert.Contains("IX_AccountTechnicalConnection_ExternalIdentity", sqlFailure.Message, StringComparison.Ordinal);
            await using var verification = new SataxisDbContext(options);
            Assert.Equal(0, await verification.AccountTechnicalConnections.CountAsync(x =>
                x.ExternalScope == "sql-test-scope"
                && x.ExternalAccountId == "sql-test-external-account"));
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            }
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task AccountMetadataCanBeEditedAndItsApplicationCanBeUnlinkedWithGovernedRevocations()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
    {
        await fixture.TestData.LoadAsync("Preparar edición gobernada de Cuenta");

        var account = await CreateIsolatedDirectoryAccountAsync(fixture.Db, "edicion-metadatos");
        account.Domain = string.IsNullOrWhiteSpace(account.Domain) ? null : account.Domain.Trim();
        await ExplicitGovernanceTestPolicies.ImmediateAsync(fixture.Db, nameof(Account));
        await ConfigureImmediateAccountRecipientsAsync(fixture.Db, account.Id);
        var templateLink = await fixture.Db.ApplicationConnectorAccountRecipients
            .Include(x => x.AccountTechnicalConnection)
            .Include(x => x.BusinessApplicationConnector)
            .Where(x => x.AccountTechnicalConnection.Account!.Username == "talvarez_pr1" && !x.IsDeleted && x.Status == "Active")
            .OrderBy(x => x.Id)
            .FirstAsync();
        var permission = await fixture.Db.TechnicalPermissions
            .Where(x => x.BusinessApplicationId == templateLink.BusinessApplicationConnector.BusinessApplicationId
                        && x.ConnectorId == templateLink.BusinessApplicationConnector.ConnectorId
                        && !x.IsDeleted && x.Status == "Active")
            .OrderBy(x => x.Id)
            .FirstAsync();
        var preparedRecipient = await EnsureScenarioRecipientAsync(fixture.Db, account.Id, permission.Id);
        var link = await fixture.Db.ApplicationConnectorAccountRecipients.Include(x => x.AccountTechnicalConnection)
            .Include(x => x.BusinessApplicationConnector).SingleAsync(x => x.Id == preparedRecipient.Id);
        link.AccountTechnicalConnection.ExternalAccountId = Guid.NewGuid().ToString("D");
        link.AccountTechnicalConnection.ExternalAccountIdType = "ObjectGuid";
        link.AccountTechnicalConnection.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        link.AccountTechnicalConnection.LastReconciledAt = DateTimeOffset.UtcNow;
        var connector = await fixture.Db.Connectors.SingleAsync(x => x.Id == permission.ConnectorId);
        var assignmentState = new TechnicalAccessAssignmentStateService(fixture.Db);
        await assignmentState.RecordObservedPermissionStateAsync(
            account.Id,
            permission.Id,
            true,
            TechnicalAccessAssignmentSourceContext.Observation(
                TechnicalAccessAssignmentSourceTypes.Connector,
                connector.PublicId.ToString(),
                connector.Name,
                evidenceReference: "precondicion-ficticia-en-bd-temporal"));
        await fixture.Db.SaveChangesAsync();
        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());
        var expectedPrivilege = !account.IsPrivileged;
        var originalUsername = account.Username;
        var originalDomain = account.Domain;

        var identityChange = await service.UpdateAccountByInternalIdsAsync(
            account.PersonId!.Value, account.Id,
            new PutAccountRequest { RowVersion = account.RowVersion, Username = "talvarez.editada", Domain = "otro-dominio",
                IsPrivileged = expectedPrivilege, Notes = "No guardar", Status = account.Status, OperationReason = "Cambiar identidad vinculada" });
        Assert.Equal(UseCaseHttpStatus.Conflict, identityChange.Status);
        var metadataChange = await service.UpdateAccountByInternalIdsAsync(
            account.PersonId!.Value,
            account.Id,
            new PutAccountRequest { RowVersion = account.RowVersion, Username = originalUsername, Domain = originalDomain,
                IsPrivileged = expectedPrivilege, Notes = "Cuenta revisada desde la ficha de la Persona", Status = account.Status, OperationReason = "Actualizar metadatos" });
        Assert.Equal(UseCaseHttpStatus.Ok, metadataChange.Status);
        await SimulateDistinctDirectoryResourceIdentitiesAsync(fixture.Db);
        fixture.Db.ChangeTracker.Clear();
        account = await fixture.Db.Accounts.SingleAsync(x => x.Id == account.Id);
        link = await fixture.Db.ApplicationConnectorAccountRecipients.Include(x => x.AccountTechnicalConnection)
            .Include(x => x.BusinessApplicationConnector).SingleAsync(x => x.Id == link.Id);
        // Identidad ficticia del receptor elegido; esta prueba no consulta AD.
        link.AccountTechnicalConnection.ExternalAccountId = Guid.NewGuid().ToString("D");
        link.AccountTechnicalConnection.ExternalAccountIdType = "ObjectGuid";
        link.AccountTechnicalConnection.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        await fixture.Db.SaveChangesAsync();
        var retirement = await service.UnlinkByInternalIdsAsync(
            account.PersonId!.Value,
            link.Id,
            new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Retirar Aplicación de la Cuenta"));
        Assert.Equal(UseCaseHttpStatus.Ok, retirement.Status);

        await fixture.Db.Entry(account).ReloadAsync();
        await fixture.Db.Entry(link).ReloadAsync();
        Assert.Equal(originalUsername, account.Username);
        Assert.Equal(originalDomain, account.Domain);
        Assert.Equal(expectedPrivilege, account.IsPrivileged);
        Assert.Equal("Cuenta revisada desde la ficha de la Persona", account.Notes);
        Assert.Equal("Named", account.AccountType);
        Assert.Equal("Retiring", link.Status);
        Assert.False(link.IsDeleted);
        var activeTaskStatuses = new[]
        {
            AccessRemediationStatuses.Created,
            AccessRemediationStatuses.PendingApproval,
            AccessRemediationStatuses.Approved,
            AccessRemediationStatuses.PendingExecution,
            AccessRemediationStatuses.Running,
            AccessRemediationStatuses.VerificationPending
        };
        Assert.False(await fixture.Db.AccessRemediationTasks.AnyAsync(x =>
            x.ApplicationConnectorAccountRecipientId == link.Id
            && x.RemediationType.EndsWith("Grant")
            && activeTaskStatuses.Contains(x.Status)));
        Assert.True(await fixture.Db.AccessRemediationTasks.AnyAsync(x =>
            x.ApplicationConnectorAccountRecipientId == link.Id
            && x.TechnicalPermissionId == permission.Id
            && x.RemediationType == "GovernedPermissionRevoke"
            && activeTaskStatuses.Contains(x.Status)));
    });

    [Fact]
    public async Task AccountDeactivationCancelsQueuedGrantsAndCreatesOnlyObservedRevocations()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Preparar desactivación segura de Cuenta");

        var account = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        if (fixture.Db.Database.IsInMemory())
            account.RowVersion = SATAxis.Application.Common.LogicalResourceVersion.Encode(1);
        var deactivationPolicy = await fixture.Db.ActionGovernancePolicies.SingleOrDefaultAsync(x =>
            x.EntityType == nameof(Account) && x.OperationType == ExecutionOperationTypes.Deactivate && x.Status == "Active");
        if (deactivationPolicy is null)
        {
            deactivationPolicy = new() { Code = "DEACTIVATION_IMMEDIATE_TEST", Name = "Desactivación inmediata para prueba de integridad",
                EntityType = nameof(Account), OperationType = ExecutionOperationTypes.Deactivate, Status = "Active" };
            fixture.Db.ActionGovernancePolicies.Add(deactivationPolicy);
        }
        deactivationPolicy.ExecutionMode = ActionExecutionModes.Immediate;
        deactivationPolicy.RequiredApprovalCount = 0;
        deactivationPolicy.ApprovalLevels = [];
        var link = await fixture.Db.ApplicationConnectorAccountRecipients
            .Include(x => x.AccountTechnicalConnection)
            .Include(x => x.BusinessApplicationConnector)
            .Where(x => x.AccountTechnicalConnection.AccountId == account.Id && !x.IsDeleted && x.Status == "Active")
            .OrderBy(x => x.Id)
            .FirstAsync();
        var permission = await fixture.Db.TechnicalPermissions
            .Where(x => x.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                        && x.ConnectorId == link.BusinessApplicationConnector.ConnectorId
                        && !x.IsDeleted && x.Status == "Active")
            .OrderBy(x => x.Id)
            .FirstAsync();
        var connector = await fixture.Db.Connectors.SingleAsync(x => x.Id == permission.ConnectorId);
        var assignmentState = new TechnicalAccessAssignmentStateService(fixture.Db);
        await assignmentState.RecordObservedPermissionStateAsync(
            account.Id,
            permission.Id,
            true,
            TechnicalAccessAssignmentSourceContext.Observation(
                TechnicalAccessAssignmentSourceTypes.Connector,
                connector.PublicId.ToString(),
                connector.Name,
                evidenceReference: "observación previa a la desactivación"));
        var pendingGrant = new AccessRemediationTask
        {
            TaskNumber = "TEST-ACCOUNT-DEACTIVATE-GRANT",
            RemediationType = "GovernedPermissionGrant",
            RecommendedAction = TechnicalPermissionOperationTypes.Grant,
            Status = AccessRemediationStatuses.PendingExecution,
            PersonId = account.PersonId,
            AccountId = account.Id,
            TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = permission.BusinessApplicationId,
            ApplicationConnectorAccountRecipientId = link.Id,
            ConnectorId = permission.ConnectorId,
            AccountTechnicalConnectionId = link.AccountTechnicalConnectionId,
            TechnicalPermissionId = permission.Id,
            AssignmentSourcesSnapshotJson = "[]",
            EffectiveOperationSnapshotJson = "{}",
            EffectiveOperationHash = "grant-before-account-deactivation"
        };
        fixture.Db.AccessRemediationTasks.Add(pendingGrant);
        await fixture.Db.SaveChangesAsync();
        var queuedGrant = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.PlatformRemediation,
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Queued,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CorrelationId = Guid.NewGuid().ToString("N"),
            EntityType = nameof(AccessRemediationTask),
            EntityId = pendingGrant.Id,
            PayloadJson = $"{{\"accessRemediationTaskId\":{pendingGrant.Id}}}",
            MaxAttempts = 3
        };
        fixture.Db.ExecutionQueueItems.Add(queuedGrant);
        await fixture.Db.SaveChangesAsync();
        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());

        var response = await service.DeactivateAccountByInternalIdsAsync(
            account.PersonId!.Value,
            account.Id,
            new ChangePersonAccountStatusRequest("Desactivar Cuenta de prueba"));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);

        await fixture.Db.Entry(account).ReloadAsync();
        await fixture.Db.Entry(pendingGrant).ReloadAsync();
        await fixture.Db.Entry(queuedGrant).ReloadAsync();
        Assert.Equal("Inactive", account.Status);
        Assert.Equal(AccessRemediationStatuses.Cancelled, pendingGrant.Status);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, queuedGrant.Status);
        Assert.True(queuedGrant.CancelRequested);
        var activeTaskStatuses = new[]
        {
            AccessRemediationStatuses.Created,
            AccessRemediationStatuses.PendingApproval,
            AccessRemediationStatuses.Approved,
            AccessRemediationStatuses.PendingExecution,
            AccessRemediationStatuses.Running,
            AccessRemediationStatuses.VerificationPending
        };
        Assert.False(await fixture.Db.AccessRemediationTasks.AnyAsync(x =>
            x.AccountId == account.Id
            && x.RemediationType.EndsWith("Grant")
            && activeTaskStatuses.Contains(x.Status)));
        Assert.Single(await fixture.Db.AccessRemediationTasks
            .Where(x => x.AccountId == account.Id
                        && x.TechnicalPermissionId == permission.Id
                        && x.RemediationType.EndsWith("Revoke")
                        && activeTaskStatuses.Contains(x.Status))
            .ToListAsync());

        await service.DeactivateAccountByInternalIdsAsync(
            account.PersonId.Value,
            account.Id,
            new ChangePersonAccountStatusRequest("Repetir desactivación de forma idempotente"));
        Assert.Single(await fixture.Db.AccessRemediationTasks
            .Where(x => x.AccountId == account.Id
                        && x.TechnicalPermissionId == permission.Id
                        && x.RemediationType.EndsWith("Revoke")
                        && activeTaskStatuses.Contains(x.Status))
            .ToListAsync());
    }

    [Fact]
    public async Task WorkerCancelsGrantWhenAccountBecomesInactiveBeforeExecution()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Preparar defensa de otorgamiento tardío");
        var account = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        account.Status = "Inactive";
        var pendingGrant = new AccessRemediationTask
        {
            TaskNumber = "TEST-INACTIVE-ACCOUNT-LATE-GRANT",
            RemediationType = "GovernedPermissionGrant",
            RecommendedAction = TechnicalPermissionOperationTypes.Grant,
            Status = AccessRemediationStatuses.PendingExecution,
            PersonId = account.PersonId,
            AccountId = account.Id,
            AssignmentSourcesSnapshotJson = "[]",
            EffectiveOperationSnapshotJson = "{}",
            EffectiveOperationHash = "late-grant-on-inactive-account",
            IsDryRunOnly = false
        };
        fixture.Db.AccessRemediationTasks.Add(pendingGrant);
        await fixture.Db.SaveChangesAsync();
        var effectiveAccess = new EffectiveAccessCalculationService(fixture.Db);
        var accountAccess = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            effectiveAccess,
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());
        var impact = new AccessImpactService(
            fixture.Db,
            new NullAuditWriter(),
            effectiveAccess,
            new PassThroughSecretProtector(),
            accountAccess);

        var result = await impact.ExecuteAccessRemediationTaskByInternalIdAsync(
            pendingGrant.Id,
            new AutomatedRemediationRequest(IsDryRun: false));

        Assert.NotNull(result);
        Assert.Equal(AccessRemediationStatuses.Cancelled, result!.Status);
        await fixture.Db.Entry(pendingGrant).ReloadAsync();
        Assert.Equal(AccessRemediationStatuses.Cancelled, pendingGrant.Status);
        using var resultSummary = JsonDocument.Parse(pendingGrant.ResultSummary);
        Assert.Equal("El otorgamiento fue cancelado porque la Cuenta ya no está activa.",
            resultSummary.RootElement.GetProperty("error").GetString());
        Assert.False(await fixture.Db.Set<PlatformAccessChangeEvidence>().AnyAsync(x =>
            x.AccessRemediationTaskId == pendingGrant.Id));
    }

    [Fact]
    public async Task AccountDeletionCancelsLegacyPendingGrantsBeforeCheckingBlockers()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Preparar eliminación de Cuenta inactiva con otorgamiento obsoleto");
        var account = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        account.Status = "Inactive";
        account.RowVersion = new byte[8]; // El proveedor InMemory no genera versiones de SQL Server.
        var previousTasks = await fixture.Db.AccessRemediationTasks
            .Where(x => x.AccountId == account.Id)
            .ToListAsync();
        foreach (var previousTask in previousTasks)
        {
            previousTask.Status = AccessRemediationStatuses.Cancelled;
        }
        var staleGrant = new AccessRemediationTask
        {
            TaskNumber = "TEST-INACTIVE-ACCOUNT-STALE-GRANT",
            RemediationType = "GovernedPermissionGrant",
            RecommendedAction = TechnicalPermissionOperationTypes.Grant,
            Status = AccessRemediationStatuses.PendingExecution,
            PersonId = account.PersonId,
            AccountId = account.Id
        };
        fixture.Db.AccessRemediationTasks.Add(staleGrant);
        await fixture.Db.SaveChangesAsync();
        Assert.False(await fixture.Db.AccountTechnicalPermissionAssignments.AnyAsync(x =>
            x.AccountId == account.Id && x.ObservedState == TechnicalAccessAssignmentStates.Present));
        Assert.False(await fixture.Db.AccountTechnicalRoleAssignments.AnyAsync(x =>
            x.AccountId == account.Id && x.ObservedState == TechnicalAccessAssignmentStates.Present));
        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter(),
            modelTasks: new AccessChangeTaskApplicationService(fixture.Db, new TestCurrentSysUserService()));

        var requested = await service.DeleteAccountAsync(
            (await fixture.Db.Persons.SingleAsync(x => x.Id == account.PersonId)).PublicId,
            account.PublicId, new("Eliminar la Cuenta lógica después de retirar accesos"));
        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var task = await fixture.Db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Account)
            && x.EntityId == account.Id && x.OperationType == ExecutionOperationTypes.Delete);
        task.Status = ExecutionQueueStatuses.Running;
        await fixture.Db.SaveChangesAsync();
        var response = await service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        await fixture.Db.Entry(staleGrant).ReloadAsync();
        Assert.Equal(AccessRemediationStatuses.Cancelled, staleGrant.Status);
        var deletedAccount = await fixture.Db.Accounts.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == account.Id);
        Assert.True(deletedAccount.IsDeleted);
    }

    [Fact]
    public async Task SynchronizeApplicationQueuesPhysicalObservationBeforeCalculatingDifferences()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Preparar sincronización física gobernada");

        var account = await fixture.Db.Accounts.SingleAsync(x => x.Username == "crojas_pr1" && x.Source == "Active Directory");
        var application = await fixture.Db.BusinessApplications.SingleAsync(x => x.Code == "452-Intranet");
        var link = await fixture.Db.ApplicationConnectorAccountRecipients.SingleAsync(x =>
            x.AccountTechnicalConnection.AccountId == account.Id
            && x.BusinessApplicationConnector.BusinessApplicationId == application.Id
            && !x.IsDeleted);
        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter(),
            new ExecutionQueueService(fixture.Db));

        var response = await service.SynchronizeByInternalIdsAsync(
            account.PersonId!.Value,
            link.Id,
            new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Consultar el acceso físico antes de remediar"));

        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>(response.Value);
        Assert.NotNull(workspace.Synchronization);
        Assert.True(workspace.Synchronization.Queued);
        var task = await fixture.Db.AccessRemediationTasks.SingleAsync(x =>
            x.ApplicationConnectorAccountRecipientId == link.Id
            && x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization");
        Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
        Assert.True(task.IsAutomatic);
        Assert.True(OperationReasonContextStorage.Read(task.OperationReasonContextJson)?.Required == true);
        var queued = await fixture.Db.ExecutionQueueItems.SingleAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == task.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution);
        Assert.Equal(ExecutionQueueNames.IamAccess, queued.QueueName);
        var repeatedResponse = await service.SynchronizeByInternalIdsAsync(
            account.PersonId.Value,
            link.Id,
            new SynchronizeApplicationConnectorAccountRecipientAccessRequest("No duplicar una sincronización física activa"));
        var repeatedWorkspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>(repeatedResponse.Value);
        Assert.NotNull(repeatedWorkspace.Synchronization);
        Assert.False(repeatedWorkspace.Synchronization.Queued);
        Assert.Single(await fixture.Db.AccessRemediationTasks.Where(x =>
            x.ApplicationConnectorAccountRecipientId == link.Id
            && x.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization").ToListAsync());
        Assert.Single(await fixture.Db.ExecutionQueueItems.Where(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == task.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution).ToListAsync());
        Assert.DoesNotContain(await fixture.Db.AccessRemediationTasks.ToListAsync(), x =>
            x.ApplicationConnectorAccountRecipientId == link.Id
            && x.RemediationType is "GovernedPermissionGrant" or "GovernedPermissionRevoke");
    }

    [Fact]
    public async Task DocumentedActiveDirectoryAccountsDoNotReceiveSyntheticObservations()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar las cuentas AD documentadas");

        var documentedAccountIds = await fixture.Db.Accounts
            .Where(x => x.Source == "Active Directory")
            .Select(x => x.Id)
            .ToArrayAsync();

        Assert.Equal(TestDataScenarioPolicy.ReusedDocumentedPersonCount, documentedAccountIds.Length);
        Assert.False(await (
            from source in fixture.Db.AccountTechnicalRoleAssignmentSources
            join assignment in fixture.Db.AccountTechnicalRoleAssignments
                on source.AccountTechnicalRoleAssignmentId equals assignment.Id
            where documentedAccountIds.Contains(assignment.AccountId)
                  && source.SourceReference == "TestPlatformObserved"
            select source.Id).AnyAsync());
        Assert.False(await (
            from source in fixture.Db.AccountTechnicalPermissionAssignmentSources
            join assignment in fixture.Db.AccountTechnicalPermissionAssignments
                on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
            where documentedAccountIds.Contains(assignment.AccountId)
                  && source.SourceReference == "TestPlatformObserved"
            select source.Id).AnyAsync());
    }

    [Fact]
    public async Task CommercialAccountsExcludeTerminatedPeopleAndRequireRealObservations()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar cuentas y accesos de Gestión Comercial");
        await AssertCommercialAccountScenarioAsync(fixture);
    }

    private static async Task AssertCommercialAccountScenarioAsync(TestFixture fixture)
    {
        var connectorId = await fixture.Db.Connectors
            .Where(x => x.Code == "SATAXIS-TEST-CONN-COMM-SQL")
            .Select(x => x.Id)
            .SingleAsync();
        var connector = await fixture.Db.Connectors.SingleAsync(x => x.Id == connectorId);
        var inventory = Assert.Single(SATAxis.Infrastructure.Operations.ConnectorAccessMechanisms.Read(connector));
        Assert.Contains("PermissionCode AS AccessCode", inventory.AccessQuery);
        Assert.Contains("PermissionCode AS AccessCode", inventory.ScopedAccessQuery);
        Assert.DoesNotContain("EmployeeNumber", inventory.AccessQuery);
        Assert.DoesNotContain("AccessMechanismId", inventory.AccessQuery);
        var commercialAccountQuery = fixture.Db.Accounts.Where(account =>
            fixture.Db.AccountTechnicalConnections.Any(link =>
                link.ConnectorId == connectorId && link.AccountId == account.Id));
        var terminatedPersonIds = await fixture.Db.Persons
            .Where(x => x.EmploymentStatus == "Terminated")
            .Select(x => x.Id)
            .ToArrayAsync();
        Assert.Equal(5, terminatedPersonIds.Length);
        Assert.False(await commercialAccountQuery.AnyAsync(x =>
            x.PersonId.HasValue
            && terminatedPersonIds.Contains(x.PersonId.Value)));

        var commercialAccounts = await commercialAccountQuery
            .Select(x => new { x.Id, x.PersonId, x.Source, x.CreatedOnPlatformAt, x.LastLoginAt })
            .ToListAsync();
        Assert.Equal(TestDataScenarioPolicy.GeneratedPersonCount - TestDataScenarioPolicy.ReusedDocumentedPersonCount
            - TestDataScenarioPolicy.TerminatedPersonCount - TestDataScenarioPolicy.UnneededCashierCommercialAccountCount,
            commercialAccounts.Count(x => x.PersonId.HasValue));
        Assert.DoesNotContain(commercialAccounts, x => !x.PersonId.HasValue);
        Assert.All(commercialAccounts, account =>
        {
            Assert.Equal("TestData", account.Source);
            Assert.Null(account.CreatedOnPlatformAt);
            Assert.Null(account.LastLoginAt);
        });

        var accountIds = commercialAccounts.Select(x => x.Id).ToArray();
        Assert.False(await fixture.Db.AccountTechnicalRoleAssignments
            .AnyAsync(x => accountIds.Contains(x.AccountId)));
        var directAssignments = await fixture.Db.AccountTechnicalPermissionAssignments
            .Where(x => accountIds.Contains(x.AccountId))
            .ToListAsync();
        Assert.NotEmpty(directAssignments);
        Assert.All(directAssignments, assignment =>
        {
            Assert.Equal(TechnicalAccessAssignmentStates.Unknown, assignment.ObservedState);
            Assert.Null(assignment.LastObservedAt);
        });
        var directAssignmentIds = directAssignments.Select(x => x.Id).ToArray();
        Assert.False(await fixture.Db.AccountTechnicalPermissionAssignmentSources
            .AnyAsync(x => directAssignmentIds.Contains(x.AccountTechnicalPermissionAssignmentId)
                && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation));
    }

    [Theory]
    [InlineData(0, AccessDeviationTypes.MissingRecipientAccount)]
    [InlineData(2, AccessDeviationTypes.AmbiguousRecipientAccount)]
    public async Task PolicySynchronizationRegistersOneRecipientAccountIncidentWhenSelectionCannotBeAutomatic(
        int candidateTechnicalConnectionCount,
        string expectedDeviationType
    )
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Preparar incidencia de Cuenta receptora para Tomás Álvarez");

        var account = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var cajeroLaborRoleId = await fixture.Db.LaborRoles
            .Where(x => x.Code == "RLAB_CAJERO")
            .Select(x => x.Id)
            .SingleAsync();
        var permission = await fixture.Db.TechnicalPermissions
            .SingleAsync(x => x.Code == TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix + "Rol_Gerente");
        Assert.False(await fixture.Db.ApplicationConnectorAccountRecipients
            .AnyAsync(x => x.PersonId == account.PersonId
                && x.BusinessApplicationConnector.BusinessApplicationId == permission.BusinessApplicationId
                && x.BusinessApplicationConnector.ConnectorId == permission.ConnectorId
                && !x.IsDeleted));
        var connectorContext = await fixture.Db.Connectors
            .Where(x => x.Id == permission.ConnectorId)
            .Select(x => new
            {
                ConnectorId = x.Id,
                x.TechnicalConnectionId,
                x.TechnicalConnection.TechnicalPlatformId
            })
            .SingleAsync();
        fixture.Db.LaborRoleTechnicalPermissionRequirements.Add(new LaborRoleTechnicalPermissionRequirement
        {
            LaborRoleId = cajeroLaborRoleId,
            TechnicalPermissionId = permission.Id
        });
        if (candidateTechnicalConnectionCount == 0)
        {
            account.Status = "Inactive";
        }
        else
        {
            fixture.Db.Accounts.Add(new Account
            {
                PersonId = account.PersonId,
                TechnicalPlatformId = account.TechnicalPlatformId,
                Username = "talvarez.alternativa",
                NormalizedUsername = "TALVAREZ.ALTERNATIVA",
                Domain = account.Domain,
                AccountType = account.AccountType,
                Status = "Active",
                Source = "Prueba de regresión"
            });
        }
        await fixture.Db.SaveChangesAsync();
        if (candidateTechnicalConnectionCount == 2)
        {
            if (!await fixture.Db.AccountTechnicalConnections.AnyAsync(x =>
                    !x.IsDeleted
                    && x.AccountId == account.Id
                    && x.ConnectorId == connectorContext.ConnectorId))
            {
                fixture.Db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
                {
                    AccountId = account.Id,
                    TechnicalConnectionId = connectorContext.TechnicalConnectionId,
                    ConnectorId = connectorContext.ConnectorId,
                    ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                    Source = "Prueba de regresión"
                });
            }
            var alternativeAccountId = await fixture.Db.Accounts
                .Where(x => x.PersonId == account.PersonId && x.Username == "talvarez.alternativa")
                .Select(x => x.Id)
                .SingleAsync();
            fixture.Db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
            {
                AccountId = alternativeAccountId,
                TechnicalConnectionId = connectorContext.TechnicalConnectionId,
                    ConnectorId = connectorContext.ConnectorId,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                Source = "Prueba de regresión"
            });
            await fixture.Db.SaveChangesAsync();
        }

        var accountTechnicalConnectionCount = await fixture.Db.AccountTechnicalConnections.CountAsync();

        var effectiveAccess = new EffectiveAccessCalculationService(fixture.Db);
        var accountAccess = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            effectiveAccess,
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter());
        var impact = new AccessImpactService(
            fixture.Db,
            new NullAuditWriter(),
            effectiveAccess,
            new PassThroughSecretProtector(),
            accountAccess);
        await impact.ReconcilePersonAccessByInternalIdAsync(
            account.PersonId!.Value,
            new AccessImpactRequest(Execute: false, DryRun: true, Reason: "Detectar Cuenta receptora no resoluble"));
        await impact.ReconcilePersonAccessByInternalIdAsync(
            account.PersonId.Value,
            new AccessImpactRequest(Execute: false, DryRun: true, Reason: "Repetir detección sin duplicar incidencia"));

        var deviations = await fixture.Db.AccessDeviations
            .Where(x => x.PersonId == account.PersonId
                        && x.TechnicalPlatformId == connectorContext.TechnicalPlatformId
                        && x.BusinessApplicationId == permission.BusinessApplicationId
                        && x.DeviationType == expectedDeviationType
                        && x.Status == AccessDeviationStatuses.Open)
            .ToListAsync();
        Assert.Single(deviations);
        Assert.Equal(accountTechnicalConnectionCount, await fixture.Db.AccountTechnicalConnections.CountAsync());
        Assert.False(await fixture.Db.ApplicationConnectorAccountRecipients.AnyAsync(x =>
            x.BusinessApplicationConnector.BusinessApplicationId == permission.BusinessApplicationId
            && x.BusinessApplicationConnector.ConnectorId == permission.ConnectorId
            && !x.IsDeleted
            && x.Status == "Active"
            && fixture.Db.Accounts.Any(accountRow =>
                accountRow.Id == x.AccountTechnicalConnection.AccountId
                && accountRow.PersonId == account.PersonId
                && accountRow.TechnicalPlatformId == connectorContext.TechnicalPlatformId)));
    }

    [Fact]
    public async Task RemovePhysicallyDeletesOnlyEntitiesDeclaredByTheManifest()
    {
        await using var fixture = await TestFixture.CreateAsync();

        var managed = new Person
        {
            EmployeeNumber = TestDataScenarioPolicy.Prefix + "PERSON-DELETE",
            FirstName = "Persona",
            LastName = "Ficticia",
            Email = "persona.ficticia@example.invalid"
        };
        var production = new Person
        {
            EmployeeNumber = "PROD-KEEP-001",
            FirstName = "Persona",
            LastName = "Productiva",
            Email = "persona.productiva@example.invalid"
        };
        fixture.Db.Persons.AddRange(managed, production);
        await fixture.Db.SaveChangesAsync();

        var manifest = JsonSerializer.Serialize(new
        {
            entities = new Dictionary<string, List<long>>
            {
                [nameof(Person)] = new() { managed.Id }
            }
        });
        fixture.Db.SystemParameters.AddRange(
            Parameter("DemoDataManifest", manifest),
            Parameter("DemoDataLoaded", "true"),
            Parameter("DemoModeEnabled", "true"),
            Parameter("DemoDataScenarioRevision", TestDataScenarioPolicy.ScenarioRevision.ToString()));
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        var removed = await fixture.TestData.RemoveAsync("Retiro físico controlado");

        Assert.False(removed.IsLoaded);
        Assert.False(removed.IsActive);
        Assert.False(await fixture.Db.Persons.IgnoreQueryFilters().AnyAsync(x => x.Id == managed.Id));
        Assert.True(await fixture.Db.Persons.IgnoreQueryFilters().AnyAsync(x => x.Id == production.Id));
        Assert.Contains(fixture.Agile.Commands, command => command.Command == AgileCommand.RetireTestData);
        Assert.Contains(fixture.Agile.Commands, command => command.Command == AgileCommand.PurgeTestData);
        var retireIndex = fixture.Agile.Commands.FindIndex(command => command.Command == AgileCommand.RetireTestData);
        var purgeIndex = fixture.Agile.Commands.FindIndex(command => command.Command == AgileCommand.PurgeTestData);
        Assert.True(retireIndex >= 0 && purgeIndex > retireIndex, "La limpieza Agile debe retirar y luego purgar antes del manifiesto.");
    }

    [Fact]
    public async Task RemoveDeletesRuntimeOriginsForEitherManifestParentAndPreservesUnrelatedHistory()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await AssertRuntimeOriginRemovalAsync(fixture);
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ScenarioLoadRemoveAndReloadPreserveUnrelatedHistoryOnTheInitialSqlSchema()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName,
            IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            var installedCompany = await fixture.Db.Companies.SingleAsync();
            Assert.Equal(DefaultCompanyDefinition.PublicId, installedCompany.PublicId);
            Assert.Equal(DefaultCompanyDefinition.Code, installedCompany.Code);
            await AssertRuntimeOriginRemovalAsync(fixture);
            var retainedVersionId = await AssertUnmanagedMatrixPreservedAsync(fixture);
            var loaded = await fixture.TestData.LoadAsync("Carga SQL completa para validar el retiro");
            Assert.True(loaded.IsLoaded);
            await AssertMainAndSoftwareSecurityAccountsAsync(fixture);
            await AssertBranchTechnicalCatalogAsync(fixture);
            var initialAccountPublicIds = await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync();
            Assert.Empty(await fixture.Db.CertificationCampaigns.ToListAsync());
            Assert.Empty(await fixture.Db.ConnectorRuns.ToListAsync());
            Assert.Empty(await fixture.Db.ScheduledJobs.ToListAsync());
            Assert.Empty(await fixture.Db.MatrixTemplates.ToListAsync());
            Assert.DoesNotContain(await fixture.Db.SecurityMatrices.ToListAsync(),
                x => x.Code.StartsWith(TestDataScenarioPolicy.Prefix, StringComparison.Ordinal));
            await AssertAccountsHaveOnlyExpectedRecipientsAsync(fixture);
            await AssertScenarioAccountPoliciesAsync(fixture);
            await AssertCommercialAccountScenarioAsync(fixture);
            await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);
            await AddDiscoveryHistoryForRemovalAsync(fixture);
            await AddOrganizationalMovementHistoryForRemovalAsync(fixture);
            await AssertEnterpriseAdScenarioAsync(fixture);
            Assert.Equal(0, loaded.Companies);
            Assert.Equal(1, await fixture.Db.Companies.CountAsync());
            Assert.Empty(await fixture.Db.ScheduledJobs.ToListAsync());
            Assert.Empty(await fixture.Db.ScheduledJobRuns.ToListAsync());
            var connection = await fixture.Db.TechnicalConnections.SingleAsync(x => x.Code == "AD_NOVA_CONNECTION");
            var originalId = connection.Id;
            var protector = new ConfigurationSecretProtector(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                { ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva" }).Build());
            const string secret = "credencial-ficticia-sql-sin-directorio-real";
            await ExplicitGovernanceTestPolicies.ImmediateAsync(fixture.Db, nameof(TechnicalConnection));
            Assert.Equal(UseCaseHttpStatus.Ok, (await new TechnicalConnectionConsoleApplicationService(fixture.Db, protector, PartialUpdateSqlFixture.Audit(fixture.Db))
                .ReplaceCredentialsAsync(connection.PublicId, new ReplaceTechnicalConnectionCredentialsRequest
                { RowVersion = connection.RowVersion, Values = new() { ["password"] = secret } })).Status);

            var admin = await fixture.Db.SysUsers.SingleAsync(x => x.Username == "admin");
            var managedApproverRole = await fixture.Db.SysRoles.SingleAsync(
                x => x.Code == TestDataScenarioPolicy.IndependentAccessApproverRoleCode);
            fixture.Db.SysUserRoles.Add(new SysUserRole
            {
                SysUserId = admin.Id,
                SysRoleId = managedApproverRole.Id
            });
            await fixture.Db.SaveChangesAsync();

            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
                fixture.TestData.RemoveAsync("Retiro SQL con fallo inducido para probar rollback"));
            fixture.Db.ChangeTracker.Clear();
            Assert.True(await fixture.Db.Persons.AnyAsync());
            Assert.Empty(await fixture.Db.ScheduledJobRuns.ToListAsync());
            Assert.True(await fixture.Db.SysRoles.AnyAsync(
                x => x.Code == TestDataScenarioPolicy.IndependentAccessApproverRoleCode));

            var externalRoleAssignment = await fixture.Db.SysUserRoles.SingleAsync(
                x => x.SysUserId == admin.Id && x.SysRoleId == managedApproverRole.Id);
            await fixture.Db.HardDeleteAsync<SysUserRole>(new[] { externalRoleAssignment.Id });

            var removed = await fixture.TestData.RemoveAsync("Retiro SQL completo con FK habilitadas");
            Assert.False(removed.IsLoaded);
            Assert.Empty(await fixture.Db.AccountDiscoveryExecutions.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.PersonOrganizationalMovements.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.AccountDiscoveryObservations.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.AccountOwnershipResolutions.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.Persons.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await fixture.Db.BusinessApplicationConnectors.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.TechnicalPermissions.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.TechnicalPermissionOperations.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.TechnicalAccessResources.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.ScheduledJobRuns.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await fixture.Db.ScheduledJobs.IgnoreQueryFilters().ToListAsync());
            Assert.Equal(DefaultCompanyDefinition.PublicId,
                await fixture.Db.Companies.IgnoreQueryFilters().Where(x => !x.IsDeleted).Select(x => x.PublicId).SingleAsync());
            Assert.Equal(retainedVersionId, (await fixture.Db.Set<SecurityMatrixVersion>().IgnoreQueryFilters().SingleAsync()).Id);
            Assert.Empty(await fixture.Db.TechnicalConnectionParameters.IgnoreQueryFilters().ToListAsync());
            var saved = await fixture.Db.SystemParameters.SingleAsync(x => x.Key == "TestDataDirectoryConnectionProtected");
            Assert.True(saved.IsSensitive);
            Assert.True(protector.IsProtected(saved.Value));
            await fixture.TestData.LoadAsync("Recarga SQL sin volver a introducir la credencial");
            await AssertMainAndSoftwareSecurityAccountsAsync(fixture);
            await AssertBranchTechnicalCatalogAsync(fixture);
            Assert.Equal(initialAccountPublicIds, await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync());
            await AssertAccountsHaveOnlyExpectedRecipientsAsync(fixture);
            await AssertScenarioAccountPoliciesAsync(fixture);
            await AssertCommercialAccountScenarioAsync(fixture);
            await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);
            await fixture.TestData.LoadAsync("Repetición SQL sin duplicar políticas del escenario");
            await AssertMainAndSoftwareSecurityAccountsAsync(fixture);
            await AssertBranchTechnicalCatalogAsync(fixture);
            Assert.Equal(initialAccountPublicIds, await fixture.Db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync());
            await AssertAccountsHaveOnlyExpectedRecipientsAsync(fixture);
            await AssertScenarioAccountPoliciesAsync(fixture);
            await AssertCommercialAccountScenarioAsync(fixture);
            await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);
            await AddDiscoveryHistoryForRemovalAsync(fixture);
            await AddOrganizationalMovementHistoryForRemovalAsync(fixture);
            await AssertEnterpriseAdScenarioAsync(fixture);
            Assert.Equal(1, await fixture.Db.Companies.CountAsync());
            var reloaded = await fixture.Db.TechnicalConnections.SingleAsync(x => x.Code == "AD_NOVA_CONNECTION");
            Assert.NotEqual(originalId, reloaded.Id);
            var parameter = await fixture.Db.TechnicalConnectionParameters.SingleAsync(x => x.TechnicalConnectionId == reloaded.Id && x.Key == "password");
            Assert.Equal(secret, protector.Unprotect(parameter.Value));
            await fixture.TestData.RemoveAsync("Retiro final SQL del escenario recargado");
            Assert.Empty(await fixture.Db.AccountDiscoveryExecutions.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.PersonOrganizationalMovements.IgnoreQueryFilters().ToArrayAsync());
            Assert.Empty(await fixture.Db.AccountOwnershipResolutions.IgnoreQueryFilters().ToArrayAsync());
            Assert.Equal(DefaultCompanyDefinition.PublicId,
                await fixture.Db.Companies.IgnoreQueryFilters().Where(x => !x.IsDeleted).Select(x => x.PublicId).SingleAsync());
        }
        finally
        {
            // Limpiar también si la preparación falló; nunca aceptar un nombre de base externo.
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ContextualRoleAdditionCapturesOnlyItsTargetsAndPreservesThemOnRetry()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName,
            IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            await fixture.TestData.LoadAsync("Escenario SQL aislado para validar el alcance contextual");
            await AssertContextualRoleAdditionScopeAsync(fixture.Db);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de la prueba de alcance.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static async Task AssertRuntimeOriginRemovalAsync(TestFixture fixture)
    {
        foreach (var (removeTask, removeJob) in new[] { (true, false), (false, true), (true, true) })
        {
            var task = new AccessRemediationTask { TaskNumber = "ORIGEN-" + Guid.NewGuid().ToString("N") };
            var retainedTask = new AccessRemediationTask { TaskNumber = "CONSERVAR-" + Guid.NewGuid().ToString("N") };
            var job = new ExecutionQueueItem { JobType = "Prueba de origen", Status = "Completed" };
            var retainedJob = new ExecutionQueueItem { JobType = "Historial ajeno", Status = "Completed" };
            fixture.Db.AddRange(task, retainedTask, job, retainedJob);
            await fixture.Db.SaveChangesAsync();
            var origins = new[]
            {
                new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = job.Id },
                new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = retainedJob.Id, IsDeleted = true },
                new AccessRemediationTaskOrigin { AccessRemediationTaskId = retainedTask.Id, ExecutionQueueItemId = job.Id },
                new AccessRemediationTaskOrigin { AccessRemediationTaskId = retainedTask.Id, ExecutionQueueItemId = retainedJob.Id }
            };
            fixture.Db.AddRange(origins);
            var entities = new Dictionary<string, long[]>();
            if (removeTask) entities[nameof(AccessRemediationTask)] = [task.Id];
            if (removeJob) entities[nameof(ExecutionQueueItem)] = [job.Id];
            var manifest = await fixture.Db.SystemParameters.SingleOrDefaultAsync(x => x.Key == "DemoDataManifest");
            if (manifest is null)
            {
                manifest = Parameter("DemoDataManifest", string.Empty);
                fixture.Db.SystemParameters.Add(manifest);
            }
            manifest.Value = JsonSerializer.Serialize(new { entities });
            await fixture.Db.SaveChangesAsync();
            fixture.Db.ChangeTracker.Clear();

            for (var attempt = 0; attempt < 2; attempt++)
            {
                var result = await fixture.TestData.RemoveAsync("Retiro controlado de trazabilidad de prueba");
                Assert.False(result.IsLoaded);
                foreach (var origin in origins)
                {
                    var shouldRemain = !(removeTask && origin.AccessRemediationTaskId == task.Id)
                        && !(removeJob && origin.ExecutionQueueItemId == job.Id);
                    Assert.Equal(shouldRemain, await fixture.Db.Set<AccessRemediationTaskOrigin>()
                        .IgnoreQueryFilters().AnyAsync(x => x.Id == origin.Id));
                }
                Assert.Equal(!removeTask, await fixture.Db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => x.Id == task.Id));
                Assert.Equal(!removeJob, await fixture.Db.ExecutionQueueItems.IgnoreQueryFilters().AnyAsync(x => x.Id == job.Id));
                Assert.True(await fixture.Db.AccessRemediationTasks.AnyAsync(x => x.Id == retainedTask.Id));
                Assert.True(await fixture.Db.ExecutionQueueItems.AnyAsync(x => x.Id == retainedJob.Id));
            }
        }
    }

    private static async Task<long> AssertUnmanagedMatrixPreservedAsync(TestFixture fixture)
    {
        var group = new MatrixGroup { Code = "SQL-RETAIN", Name = "Grupo conservado" };
        fixture.Db.Add(group);
        await fixture.Db.SaveChangesAsync();
        var managed = new SecurityMatrix { MatrixGroupId = group.Id, Code = "SQL-MANAGED", Name = "Matriz de prueba" };
        var retained = new SecurityMatrix { MatrixGroupId = group.Id, Code = "SQL-RETAIN", Name = "Matriz ajena" };
        fixture.Db.AddRange(managed, retained);
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();
        managed = await fixture.Db.Set<SecurityMatrix>().SingleAsync(x => x.PublicId == managed.PublicId);
        retained = await fixture.Db.Set<SecurityMatrix>().SingleAsync(x => x.PublicId == retained.PublicId);
        Assert.True(managed.Id > 0 && retained.Id > 0, "Las matrices deben tener claves persistidas antes de crear sus versiones.");
        fixture.Db.ChangeTracker.Clear();
        var managedVersion = new SecurityMatrixVersion { SecurityMatrixId = managed.Id, VersionNumber = 1 };
        var retainedVersion = new SecurityMatrixVersion { SecurityMatrixId = retained.Id, VersionNumber = 1 };
        fixture.Db.AddRange(managedVersion, retainedVersion);
        await fixture.Db.SaveChangesAsync();
        // Completar el ciclo con las claves persistidas, sin reutilizar el grafo de inserción.
        fixture.Db.ChangeTracker.Clear();
        managed = await fixture.Db.Set<SecurityMatrix>().SingleAsync(x => x.PublicId == managed.PublicId);
        retained = await fixture.Db.Set<SecurityMatrix>().SingleAsync(x => x.PublicId == retained.PublicId);
        managed.CurrentVersionId = managed.PublishedVersionId = managedVersion.Id;
        retained.CurrentVersionId = retained.PublishedVersionId = retainedVersion.Id;
        var manifest = await fixture.Db.SystemParameters.SingleOrDefaultAsync(x => x.Key == "DemoDataManifest");
        if (manifest is null)
        {
            manifest = Parameter("DemoDataManifest", string.Empty);
            fixture.Db.Add(manifest);
        }
        manifest.Value = JsonSerializer.Serialize(new { entities = new Dictionary<string, long[]>
        {
            [nameof(SecurityMatrix)] = [managed.Id],
            [nameof(SecurityMatrixVersion)] = [managedVersion.Id]
        } });
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();
        await fixture.TestData.RemoveAsync("Eliminar únicamente la matriz declarada");
        Assert.False(await fixture.Db.Set<SecurityMatrix>().IgnoreQueryFilters().AnyAsync(x => x.Id == managed.Id));
        Assert.False(await fixture.Db.Set<SecurityMatrixVersion>().IgnoreQueryFilters().AnyAsync(x => x.Id == managedVersion.Id));
        var unchanged = await fixture.Db.Set<SecurityMatrix>().SingleAsync(x => x.Id == retained.Id);
        Assert.Equal(retainedVersion.Id, unchanged.CurrentVersionId);
        Assert.Equal(retainedVersion.Id, unchanged.PublishedVersionId);
        return retainedVersion.Id;
    }

    [Fact]
    public async Task RemoveDetachesCampaignClonesBeforeDeletingManagedSources()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var source = new CertificationCampaign
        {
            Code = "DEMO-SOURCE",
            Name = "Campaña fuente demo",
            Description = "Fuente administrada por el manifiesto",
            ScopeJson = "{\"dimensions\":[]}",
            Status = CertificationCampaignStatuses.Draft,
            VersionNumber = 1
        };
        fixture.Db.CertificationCampaigns.Add(source);
        await fixture.Db.SaveChangesAsync();
        var managedClone = new CertificationCampaign
        {
            Code = "DEMO-CLONE",
            Name = "Clon administrado",
            Description = "Clon administrado por el manifiesto",
            ScopeJson = source.ScopeJson,
            Status = CertificationCampaignStatuses.Draft,
            SourceCertificationCampaignId = source.Id,
            VersionNumber = 2
        };
        fixture.Db.CertificationCampaigns.Add(managedClone);
        await fixture.Db.SaveChangesAsync();
        var retainedClone = new CertificationCampaign
        {
            Code = "USER-CLONE",
            Name = "Clon conservado",
            Description = "Campaña ajena al manifiesto",
            ScopeJson = source.ScopeJson,
            Status = CertificationCampaignStatuses.Draft,
            SourceCertificationCampaignId = managedClone.Id,
            VersionNumber = 3
        };
        fixture.Db.CertificationCampaigns.Add(retainedClone);
        await fixture.Db.SaveChangesAsync();

        var manifest = JsonSerializer.Serialize(new
        {
            entities = new Dictionary<string, List<long>>
            {
                [nameof(CertificationCampaign)] = new() { source.Id, managedClone.Id }
            }
        });
        fixture.Db.SystemParameters.AddRange(
            Parameter("DemoDataManifest", manifest),
            Parameter("DemoDataLoaded", "true"),
            Parameter("DemoModeEnabled", "true"),
            Parameter("DemoDataScenarioRevision", TestDataScenarioPolicy.ScenarioRevision.ToString()));
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        await fixture.TestData.RemoveAsync("Retiro con clones de campaña");
        fixture.Db.ChangeTracker.Clear();

        Assert.False(await fixture.Db.CertificationCampaigns.IgnoreQueryFilters().AnyAsync(x => x.Id == source.Id));
        Assert.False(await fixture.Db.CertificationCampaigns.IgnoreQueryFilters().AnyAsync(x => x.Id == managedClone.Id));
        var retained = await fixture.Db.CertificationCampaigns.IgnoreQueryFilters().SingleAsync(x => x.Id == retainedClone.Id);
        Assert.Null(retained.SourceCertificationCampaignId);
        Assert.False(retained.IsDeleted);
    }

    [Fact]
    public async Task RemoveDetachesManagedOwnerAndPreservesDefaultCompanyOnRetainedCampaign()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Carga para retiro con propietario conservado");
        var managedOwnerId = await fixture.Db.Persons
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .FirstAsync();
        var defaultCompanyId = await fixture.Db.Companies
            .Where(x => x.PublicId == DefaultCompanyDefinition.PublicId)
            .Select(x => x.Id)
            .SingleAsync();
        var retainedCampaign = new CertificationCampaign
        {
            Code = "USER-CAMPAIGN-WITH-DEMO-OWNER",
            Name = "Campaña conservada con propietario demo",
            Description = "Campaña ajena al manifiesto",
            ScopeJson = "{\"dimensions\":[]}",
            Status = CertificationCampaignStatuses.Draft,
            OwnerPersonId = managedOwnerId,
            CompanyId = defaultCompanyId,
            VersionNumber = 1
        };
        fixture.Db.CertificationCampaigns.Add(retainedCampaign);
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        await fixture.TestData.RemoveAsync("Retiro con propietario de campaña conservada");
        fixture.Db.ChangeTracker.Clear();

        var retained = await fixture.Db.CertificationCampaigns.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == retainedCampaign.Id);
        Assert.Null(retained.OwnerPersonId);
        Assert.Equal(defaultCompanyId, retained.CompanyId);
        Assert.False(retained.IsDeleted);
        Assert.False(await fixture.Db.Persons.IgnoreQueryFilters().AnyAsync(x => x.Id == managedOwnerId));
        Assert.True(await fixture.Db.Companies.IgnoreQueryFilters().AnyAsync(x => x.Id == defaultCompanyId && !x.IsDeleted));
    }

    [Fact]
    public async Task RemoveAlsoDeletesRuntimeDependenciesCreatedForDemoAccounts()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Preparar dependencias operativas posteriores a la carga demo");

        var applicationConnectorAccountRecipient = await fixture.Db.ApplicationConnectorAccountRecipients
            .Include(candidate => candidate.AccountTechnicalConnection)
            .Include(candidate => candidate.BusinessApplicationConnector)
            .FirstAsync(candidate => !candidate.IsDeleted);
        var accountTechnicalConnection = applicationConnectorAccountRecipient.AccountTechnicalConnection;
        var account = await fixture.Db.Accounts.SingleAsync(candidate => candidate.Id == accountTechnicalConnection.AccountId);
        var businessApplicationConnector = applicationConnectorAccountRecipient.BusinessApplicationConnector;
        var connector = await fixture.Db.Connectors.SingleAsync(candidate => candidate.Id == businessApplicationConnector.ConnectorId);

        var task = new AccessRemediationTask
        {
            TaskNumber = "TEST-DEMO-DELETE-001",
            RemediationType = "GovernedAccountResolveOrLink",
            RecommendedAction = "Resolver identidad externa",
            PersonId = account.PersonId,
            AccountId = account.Id,
            BusinessApplicationId = businessApplicationConnector.BusinessApplicationId,
            ApplicationConnectorAccountRecipientId = applicationConnectorAccountRecipient.Id,
            ConnectorId = connector.Id,
            AccountTechnicalConnectionId = accountTechnicalConnection.Id,
            Status = AccessRemediationStatuses.PendingExecution,
            IsAutomatic = true
        };
        fixture.Db.AccessRemediationTasks.Add(task);
        await fixture.Db.SaveChangesAsync();

        var queueItem = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask),
            EntityId = task.Id,
            RequestSource = "Prueba de eliminación demo"
        };
        fixture.Db.ExecutionQueueItems.Add(queueItem);
        fixture.Db.AccessRemediationEvidences.Add(new AccessRemediationEvidence
        {
            AccessRemediationTaskId = task.Id,
            FileName = "evidencia-demo.txt",
            ContentType = "text/plain",
            StorageReference = "demo://evidencia",
            ContentHash = "TEST",
            Notes = "Dependencia creada después del manifiesto."
        });
        fixture.Db.AutomatedRemediationRuns.Add(new AutomatedRemediationRun
        {
            AccessRemediationTaskId = task.Id,
            ConnectorId = connector.Id,
            Operation = "Resolve",
            Status = "Pending",
            RequestedAt = DateTimeOffset.UtcNow
        });
        await fixture.Db.SaveChangesAsync();

        fixture.Db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
        {
            ExecutionQueueItemId = queueItem.Id,
            Timestamp = DateTimeOffset.UtcNow,
            Level = "Info",
            Message = "Dependencia posterior a la carga demo.",
            DetailsJson = "{}"
        });
        fixture.Db.ExecutionQueueItemResources.Add(new ExecutionQueueItemResource
        {
            ExecutionQueueItemId = queueItem.Id,
            ResourceKey = "test-data:runtime-dependency",
            ResourceSequence = 1,
            AccessMode = "Exclusive",
            IsPrimary = true,
            SafeDescription = "Dependencia posterior a la carga demo."
        });
        fixture.Db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = queueItem.Id,
            EntityType = nameof(AccessRemediationTask),
            EntityId = task.Id,
            Status = AccessChangeSnapshotStatuses.PendingExecution,
            CreatedAt = DateTimeOffset.UtcNow
        });
        fixture.Db.PlatformAccessChangeEvidence.Add(new PlatformAccessChangeEvidence
        {
            ExecutionQueueItemId = queueItem.Id,
            AccessRemediationTaskId = task.Id,
            ConnectorId = connector.Id,
            PersonId = account.PersonId,
            AccountId = account.Id,
            Operation = "Resolve",
            PlatformType = connector.TechnicalConnection.Type,
            Target = account.Username,
            Status = "Pending",
            StartedAt = DateTimeOffset.UtcNow
        });
        await fixture.Db.SaveChangesAsync();

        var applicationConnectorAccountRecipientId = applicationConnectorAccountRecipient.Id;
        var accountTechnicalConnectionId = accountTechnicalConnection.Id;
        var taskId = task.Id;
        var queueItemId = queueItem.Id;

        await fixture.TestData.RemoveAsync("Eliminar escenario con dependencias operativas");

        Assert.False(await fixture.Db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(x => x.Id == applicationConnectorAccountRecipientId));
        Assert.False(await fixture.Db.AccountTechnicalConnections.IgnoreQueryFilters().AnyAsync(x => x.Id == accountTechnicalConnectionId));
        Assert.False(await fixture.Db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => x.Id == taskId));
        Assert.False(await fixture.Db.AccessRemediationEvidences.IgnoreQueryFilters().AnyAsync(x => x.AccessRemediationTaskId == taskId));
        Assert.False(await fixture.Db.AutomatedRemediationRuns.IgnoreQueryFilters().AnyAsync(x => x.AccessRemediationTaskId == taskId));
        Assert.False(await fixture.Db.ExecutionQueueItems.IgnoreQueryFilters().AnyAsync(x => x.Id == queueItemId));
        Assert.False(await fixture.Db.ExecutionQueueItemLogs.IgnoreQueryFilters().AnyAsync(x => x.ExecutionQueueItemId == queueItemId));
        Assert.False(await fixture.Db.ExecutionQueueItemResources.IgnoreQueryFilters().AnyAsync(x => x.ExecutionQueueItemId == queueItemId));
        Assert.False(await fixture.Db.AccessChangeEntitySnapshots.IgnoreQueryFilters().AnyAsync(x => x.ExecutionQueueItemId == queueItemId));
        Assert.False(await fixture.Db.PlatformAccessChangeEvidence.IgnoreQueryFilters().AnyAsync(x => x.AccessRemediationTaskId == taskId));
    }

    [Fact]
    public async Task RemoveAlsoDeletesRuntimeOrganizationDependenciesAndPreservesRetainedRoots()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Preparar dependencias organizativas posteriores a la carga demo");

        var managedPerson = await fixture.Db.Persons.OrderBy(x => x.Id).FirstAsync();
        var managedOrganizationUnit = await fixture.Db.OrganizationUnits.OrderBy(x => x.Id).FirstAsync();
        managedOrganizationUnit.ResponsiblePersonId = managedPerson.Id;

        var retainedType = new OrganizationUnitType
        {
            Code = "USER-OU-TYPE",
            Name = "Tipo conservado"
        };
        var retainedPosition = new Position
        {
            Code = "USER-POSITION",
            Name = "Posición conservada"
        };
        var retainedLaborRole = new LaborRole
        {
            Code = "USER-LABOR-ROLE",
            Name = "Rol laboral conservado"
        };
        fixture.Db.AddRange(retainedType, retainedPosition, retainedLaborRole);
        await fixture.Db.SaveChangesAsync();

        var retainedOrganizationUnit = new OrganizationUnit
        {
            Code = "USER-OU",
            Name = "Unidad conservada",
            OrganizationUnitTypeId = retainedType.Id,
            ResponsiblePersonId = managedPerson.Id
        };
        var runtimePair = new OrganizationUnitPosition
        {
            OrganizationUnitId = managedOrganizationUnit.Id,
            PositionId = retainedPosition.Id
        };
        fixture.Db.AddRange(retainedOrganizationUnit, runtimePair);
        await fixture.Db.SaveChangesAsync();

        var runtimeAssignment = new PersonOrganizationalAssignment
        {
            PersonId = managedPerson.Id,
            OrganizationUnitPositionId = runtimePair.Id,
            ValidFrom = DateTimeOffset.UtcNow,
            AssignmentSource = "Prueba de eliminación demo"
        };
        var runtimePairLaborRole = new OrganizationUnitPositionLaborRole
        {
            OrganizationUnitPositionId = runtimePair.Id,
            LaborRoleId = retainedLaborRole.Id
        };
        fixture.Db.AddRange(runtimeAssignment, runtimePairLaborRole);
        await fixture.Db.SaveChangesAsync();

        var runtimeAdditionalRole = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = managedPerson.Id,
            LaborRoleId = retainedLaborRole.Id,
            PersonOrganizationalAssignmentId = runtimeAssignment.Id,
            ValidFrom = DateTimeOffset.UtcNow,
            AssignmentSource = "Prueba de eliminación demo",
            AssignmentReason = "Validar dependencias creadas después del manifiesto"
        };
        fixture.Db.Add(runtimeAdditionalRole);
        await fixture.Db.SaveChangesAsync();

        var retainedTypeId = retainedType.Id;
        var retainedOrganizationUnitId = retainedOrganizationUnit.Id;
        var retainedPositionId = retainedPosition.Id;
        var retainedLaborRoleId = retainedLaborRole.Id;
        var runtimePairId = runtimePair.Id;
        var runtimeAssignmentId = runtimeAssignment.Id;
        var runtimePairLaborRoleId = runtimePairLaborRole.Id;
        var runtimeAdditionalRoleId = runtimeAdditionalRole.Id;

        fixture.Db.ChangeTracker.Clear();
        await fixture.TestData.RemoveAsync("Eliminar escenario con dependencias organizativas");
        fixture.Db.ChangeTracker.Clear();

        Assert.False(await fixture.Db.OrganizationUnitPositions.IgnoreQueryFilters().AnyAsync(x => x.Id == runtimePairId));
        Assert.False(await fixture.Db.PersonOrganizationalAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == runtimeAssignmentId));
        Assert.False(await fixture.Db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == runtimePairLaborRoleId));
        Assert.False(await fixture.Db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == runtimeAdditionalRoleId));
        Assert.True(await fixture.Db.OrganizationUnitTypes.IgnoreQueryFilters().AnyAsync(x => x.Id == retainedTypeId));
        Assert.True(await fixture.Db.Positions.IgnoreQueryFilters().AnyAsync(x => x.Id == retainedPositionId));
        Assert.True(await fixture.Db.LaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == retainedLaborRoleId));
        var retainedUnit = await fixture.Db.OrganizationUnits.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == retainedOrganizationUnitId);
        Assert.Null(retainedUnit.ResponsiblePersonId);
        Assert.False(retainedUnit.IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "ExtendedScenario")]
    public Task ExplicitPlatformCampaignsProduceAuditableResultsWithoutSeededHistory()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
    {
        // InMemory sustituye AD y SQL por TestData y su captura sí aporta evidencia.
        // Este caso necesita los tipos reales y sus fuentes sin credenciales.
        await fixture.TestData.LoadAsync("Escenario bancario para certificación integral");
        Assert.Empty(await fixture.Db.CertificationCampaigns.ToListAsync());
        Assert.Empty(await fixture.Db.CertificationCampaignRuns.ToListAsync());
        Assert.Empty(await fixture.Db.ExecutionQueueItems
            .Where(x => x.JobType == CertificationCampaignQueueJobTypes.Execute).ToListAsync());
        await AssertSeedHasNoSyntheticPhysicalObservationsAsync(fixture);

        var platformCampaigns = new[]
        {
            await CreateCertificationCampaignForTestAsync(fixture, "CORE"),
            await CreateCertificationCampaignForTestAsync(fixture, "COMM")
        };
        await EnsureActiveSysUsersForCampaignOwnersAsync(fixture.Db);
        Assert.All(platformCampaigns, campaign =>
        {
            Assert.Equal(CertificationCampaignStatuses.Scheduled, campaign.Status);
            Assert.Equal("Manual", campaign.Schedule);
            Assert.Null(campaign.StartDate);
            Assert.Equal("NotStarted", campaign.LastExecutionStatus);
            Assert.True(campaign.OwnerPersonId.HasValue);
            Assert.Contains("FreshConnectorCapture", campaign.ScopeJson, StringComparison.Ordinal);
        });

        foreach (var campaign in platformCampaigns)
        {
            fixture.Db.ChangeTracker.Clear();
            var expectedCertifierSysUserId = await fixture.Db.SysUsers.AsNoTracking()
                .Where(x => x.PersonId == campaign.OwnerPersonId && x.IsActive)
                .Select(x => x.Id)
                .SingleAsync();
            var result = await fixture.Campaigns.ExecuteAsync(campaign.PublicId, "WindowsService");

            Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, result.Run.Status);
            Assert.True(result.Run.TotalItems > 0, $"La campaña {campaign.Code} no generó ítems certificables.");
            // El escenario sólo carga acceso esperado. Sin evidencia externa no se
            // acredita conformidad, ausencia física ni un hallazgo de Cuenta huérfana.
            Assert.Equal(0, result.Run.CompliantCount);
            Assert.True(result.Run.NotEvaluableCount > 0,
                $"La campaña {campaign.Code} sin evidencia externa debe informar accesos no evaluables.");
            Assert.Equal(0, result.Run.MissingCount + result.Run.ExcessCount
                + result.Run.ForbiddenCount + result.Run.OrphanCount);
            Assert.Contains(result.Events, line => line.Contains("evidencia", StringComparison.OrdinalIgnoreCase));

            var runEntity = await fixture.Db.CertificationCampaignRuns.AsNoTracking()
                .SingleAsync(x => x.PublicId == result.Run.Id);
            Assert.Equal(campaign.OwnerPersonId, runEntity.OwnerPersonIdSnapshot);
            Assert.True(expectedCertifierSysUserId > 0);
            var certificationEvidencePackage = await fixture.Db.CertificationEvidencePackages.AsNoTracking()
                .SingleAsync(x => x.CertificationCampaignRunId == runEntity.Id);
            Assert.Equal("Sealed", certificationEvidencePackage.Status);
            Assert.Matches("^[0-9a-f]{64}$", certificationEvidencePackage.IntegrityHash);
            Assert.True(await fixture.Db.CertificationCampaignEvents.AsNoTracking()
                .AnyAsync(x => x.CertificationCampaignRunId == runEntity.Id));

            var items = await fixture.Db.CertificationItems.AsNoTracking()
                .Where(x => x.CertificationCampaignRunId == runEntity.Id)
                .Take(500)
                .ToListAsync();
            Assert.NotEmpty(items);
            Assert.All(items, item =>
            {
                Assert.False(string.IsNullOrWhiteSpace(item.EvaluationExplanation));
                Assert.False(string.IsNullOrWhiteSpace(item.ExpectedAccessSourcesJson));
                Assert.False(string.IsNullOrWhiteSpace(item.ObservedAccessSourcesJson));
                Assert.False(string.IsNullOrWhiteSpace(item.EvidencePackageItemReference));
                Assert.Equal(CertificationEvaluationVersions.Current, item.EvaluationVersion);
            });
        }

        Assert.Equal(platformCampaigns.Length,
            await fixture.Db.CertificationCampaignRuns.CountAsync(x => x.Status == CertificationCampaignRunStatuses.PendingVerification));
        Assert.Equal(platformCampaigns.Length,
            await fixture.Db.CertificationEvidencePackages.CountAsync(x => x.Status == "Sealed"));
        Assert.Equal(0, await fixture.Db.CertificationCampaigns.CountAsync(x =>
            x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "CERT-TRIBE-")));
        Assert.True(await fixture.Db.CertificationItems.CountAsync() > 0);
        Assert.Equal(0, await fixture.Db.AccessDeviations.CountAsync());
        Assert.Equal(0, await fixture.Db.AccessRemediationTasks.CountAsync());
    });

    [Fact]
    public async Task CertificationPreservesExpectedAccessWhenTheExactRecipientAccountIsMissing()
    {
        await using var fixture = await TestFixture.CreateAsync(useRealScopeResolver: true);
        await fixture.TestData.LoadAsync("Escenario bancario para cuenta receptora faltante");

        var person = await fixture.Db.Persons
            .SingleAsync(x => x.EmployeeNumber == "SATAXIS-TEST-0001");
        var application = await fixture.Db.BusinessApplications
            .SingleAsync(x => x.Code == "452-Intranet");
        var campaign = await CreateCertificationCampaignForTestAsync(fixture, ownerPersonId: person.Id);
        await EnsureActiveSysUsersForCampaignOwnersAsync(fixture.Db);
        campaign = await fixture.Db.CertificationCampaigns.SingleAsync(x => x.Id == campaign.Id);
        campaign.Status = CertificationCampaignStatuses.Scheduled;
        campaign.ScopeJson = JsonSerializer.Serialize(new
        {
            requestId = Guid.NewGuid(),
            scopeDefinition = new
            {
                orientation = "OrganizationalToTechnical",
                organizationalSelection = new
                {
                    all = false,
                    dimensions = new[]
                    {
                        new
                        {
                            type = "Person",
                            includedIds = new[] { person.PublicId },
                            excludedIds = Array.Empty<Guid>(),
                            includeDescendants = false
                        }
                    }
                },
                technicalSelection = new
                {
                    all = true,
                    dimensions = Array.Empty<object>()
                }
            },
            campaignName = "Prueba integrada de receptora faltante",
            ownerPersonId = person.PublicId,
            executionMode = "RunNow",
            remediationMode = "None"
        });
        var recipient = await fixture.Db.ApplicationConnectorAccountRecipients
            .Include(x => x.BusinessApplicationConnector)
            .SingleAsync(x => x.PersonId == person.Id
                              && x.BusinessApplicationConnector.BusinessApplicationId == application.Id);
        recipient.IsDeleted = true;
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        var result = await fixture.Campaigns.ExecuteAsync(campaign.PublicId, "WindowsService");

        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, result.Run.Status);
        Assert.True(result.Run.NotEvaluableCount > 0,
            $"Ítems={result.Run.TotalItems}; evaluaciones={result.Evaluations.Count}; "
            + string.Join("; ", result.Evaluations.Take(5).Select(x =>
                $"persona={x.PersonId}, aplicacion={x.BusinessApplicationId}, resultado={x.AccessComparisonResult}, causa={x.EvaluationReasonCode}")));
        Assert.Contains(result.Evaluations, evaluation =>
            evaluation.PersonId == person.Id
            && evaluation.BusinessApplicationId == application.Id
            && evaluation.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
            && evaluation.EvaluationReasonCode == CertificationEvaluationReasonCodes.MissingRecipientAccount
            && evaluation.AccountId is null
            && evaluation.RecipientResolution?.CandidateCount == 0);
        var incident = Assert.Single(await fixture.Db.AccessDeviations
            .Where(x => x.DeviationType == AccessDeviationTypes.MissingRecipientAccount)
            .ToListAsync());
        Assert.Equal(AccessDeviationStatuses.Open, incident.Status);
        Assert.Equal(person.Id, incident.PersonId);
        Assert.Equal(application.Id, incident.BusinessApplicationId);
    }

    [Fact]
    public async Task NominalResultsUseEvidencePerPersonAndKeepQueriesConsistent()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Escenario bancario para resultados nominales");
        var campaign = await CreateCertificationCampaignForTestAsync(fixture, "CORE");
        await EnsureActiveSysUsersForCampaignOwnersAsync(fixture.Db);
        var execution = await fixture.Campaigns.ExecuteAsync(campaign.PublicId, "WindowsService");
        var run = await fixture.Db.CertificationCampaignRuns
            .SingleAsync(x => x.PublicId == execution.Run.Id);
        var initial = await fixture.Campaigns.GetPersonResultsAsync(
            execution.Run.Id,
            new CertificationPersonResultQuery(Page: 1, PageSize: 100));
        Assert.NotNull(initial);
        Assert.NotNull(execution.PersonResults);
        Assert.Equal(initial.Counts.Total, execution.PersonResults.Count);
        Assert.Equal(
            execution.PersonResults.Count,
            execution.PersonResults.Select(x => x.Person.PersonId).Distinct().Count());
        var personIds = initial.Items
            .Where(x => x.Metrics.TotalItems > 0)
            .Select(x => x.Person.PersonId)
            .Take(2)
            .ToArray();
        Assert.Equal(2, personIds.Length);
        var itemsByPerson = (await fixture.Db.CertificationItems
                .Where(x => x.CertificationCampaignRunId == run.Id
                            && x.PersonId.HasValue
                            && personIds.Contains(x.PersonId.Value))
                .ToListAsync())
            .GroupBy(x => x.PersonId!.Value)
            .ToDictionary(x => x.Key, x => x.ToList());
        Assert.All(personIds, personId => Assert.True(itemsByPerson.ContainsKey(personId)));

        foreach (var item in itemsByPerson[personIds[0]])
            item.AccessComparisonResult = CertificationAccessComparisonResults.Compliant;
        foreach (var item in itemsByPerson[personIds[1]])
            item.AccessComparisonResult = CertificationAccessComparisonResults.Compliant;
        itemsByPerson[personIds[1]][0].AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable;
        run.EvidenceStatus = "Partial";
        await fixture.Db.SaveChangesAsync();

        var certifiedPerson = await fixture.Db.Persons.AsNoTracking()
            .SingleAsync(x => x.Id == personIds[0]);
        var incompletePerson = await fixture.Db.Persons.AsNoTracking()
            .SingleAsync(x => x.Id == personIds[1]);
        var all = await fixture.Campaigns.GetPersonResultsAsync(
            execution.Run.Id,
            new CertificationPersonResultQuery(Page: 1, PageSize: 100));

        Assert.NotNull(all);
        Assert.Equal(all.Items.Count, all.Items.Select(x => x.Person.PersonId).Distinct().Count());
        Assert.Equal(all.Counts.Total, all.Counts.CertifiedWithoutFindings + all.Counts.WithFindings + all.Counts.CoverageIncomplete + all.Counts.NoApplicableAccess);
        Assert.All(all.Items, item => Assert.Equal(campaign.CompanyId, item.Person.CompanyId));
        Assert.Equal(CertificationPersonResultStatuses.CertifiedWithoutFindings, all.Items[0].Metrics.Status);

        var firstAllPage = await fixture.Campaigns.GetPersonResultsAsync(
            execution.Run.Id,
            new CertificationPersonResultQuery(Page: 1, PageSize: 1));
        Assert.NotNull(firstAllPage);
        Assert.Single(firstAllPage.Items);
        Assert.Equal(CertificationPersonResultStatuses.CertifiedWithoutFindings, firstAllPage.Items[0].Metrics.Status);

        var certifiedPage = await fixture.Campaigns.GetPersonResultsAsync(
            execution.Run.Id,
            new CertificationPersonResultQuery(
                Page: 1,
                PageSize: 1,
                Search: certifiedPerson.EmployeeNumber,
                Status: CertificationPersonResultStatuses.CertifiedWithoutFindings));
        Assert.NotNull(certifiedPage);
        Assert.Equal(1, certifiedPage.TotalCount);
        Assert.Equal(1, certifiedPage.Counts.Total);
        Assert.Equal(1, certifiedPage.Counts.CertifiedWithoutFindings);
        Assert.Single(certifiedPage.Items);
        Assert.Equal(certifiedPerson.Id, certifiedPage.Items[0].Person.PersonId);
        Assert.Equal(CertificationPersonResultStatuses.CertifiedWithoutFindings, certifiedPage.Items[0].Metrics.Status);

        var incompletePage = await fixture.Campaigns.GetPersonResultsAsync(
            execution.Run.Id,
            new CertificationPersonResultQuery(
                Page: 1,
                PageSize: 1,
                Search: incompletePerson.EmployeeNumber,
                Status: CertificationPersonResultStatuses.CoverageIncomplete));
        Assert.NotNull(incompletePage);
        Assert.Equal(1, incompletePage.TotalCount);
        Assert.Equal(1, incompletePage.Counts.Total);
        Assert.Equal(1, incompletePage.Counts.CoverageIncomplete);
        Assert.Single(incompletePage.Items);
        Assert.Equal(incompletePerson.Id, incompletePage.Items[0].Person.PersonId);
        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, incompletePage.Items[0].Metrics.Status);

        var evidenceSources = JsonSerializer.Deserialize<List<CertificationEvidenceSourceResult>>(run.EvidenceSourcesJson);
        Assert.NotNull(evidenceSources);
        Assert.NotEmpty(evidenceSources);
        var failedConnectorId = evidenceSources[0].ConnectorId;
        Assert.NotEqual(Guid.Empty, failedConnectorId);
        var scopeSnapshot = JsonNode.Parse(run.ScopeSnapshotJson)!.AsObject();
        scopeSnapshot["technicalScopeApplications"] = JsonSerializer.SerializeToNode(new[]
        {
            new CertificationHierarchyTechnicalApplication(
                null,
                "TEST",
                "Plataforma con evidencia incompleta",
                1,
                "TEST",
                "Aplicación con evidencia incompleta",
                new[] { failedConnectorId })
        });
        run.ScopeSnapshotJson = scopeSnapshot.ToJsonString();
        run.EvidenceStatus = "Partial";
        run.EvidenceSourcesJson = JsonSerializer.Serialize(new[] { evidenceSources[0] with
        {
            Status = "Failed",
            RunId = null,
            RecordsRead = 0,
            RecordsNormalized = 0,
            ErrorCount = 1,
            WarningCount = 0,
            CapturedAt = null,
            Message = "Error de prueba"
        } });
        await fixture.Db.SaveChangesAsync();

        var allWithIncompleteScopedEvidence = await fixture.Campaigns.GetPersonResultsAsync(
            execution.Run.Id,
            new CertificationPersonResultQuery(Page: 1, PageSize: 100));

        Assert.NotNull(allWithIncompleteScopedEvidence);
        Assert.Equal(all.Counts.CoverageIncomplete, allWithIncompleteScopedEvidence.Counts.CoverageIncomplete);
        Assert.Equal(all.Items.OrderBy(item => item.Person.PersonId)
                .Select(item => (item.Person.PersonId, item.Metrics.Status)),
            allWithIncompleteScopedEvidence.Items.OrderBy(item => item.Person.PersonId)
                .Select(item => (item.Person.PersonId, item.Metrics.Status)));
    }

    [Fact]
    public async Task CampaignCannotExecuteWhenOwnerPersonHasNoActiveSysUser()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var campaignEntity = fixture.Db.Model.FindEntityType(typeof(CertificationCampaign));
        var sysUserEntity = fixture.Db.Model.FindEntityType(typeof(SysUser));
        Assert.Contains(campaignEntity!.GetForeignKeys(), foreignKey =>
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(CertificationCampaign.OwnerPersonId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        Assert.Contains(sysUserEntity!.GetForeignKeys(), foreignKey =>
            foreignKey.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(SysUser.PersonId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        Assert.True(sysUserEntity.GetIndexes().Single(index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(SysUser.PersonId) })).IsUnique);

        await fixture.TestData.LoadAsync("Escenario sin usuario activo para la Persona responsable");
        var campaign = await CreateCertificationCampaignForTestAsync(fixture);
        await EnsureActiveSysUsersForCampaignOwnersAsync(fixture.Db);
        var ownerSysUser = await fixture.Db.SysUsers
            .SingleAsync(x => x.PersonId == campaign.OwnerPersonId);
        ownerSysUser.IsActive = false;
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Campaigns.ExecuteAsync(campaign.PublicId, "WindowsService"));

        Assert.Contains("no tiene un Usuario del Sistema activo asociado", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, await fixture.Db.CertificationCampaignRuns.CountAsync());
    }

    [Fact]
    public async Task CampaignCannotExecuteWhenOwnerPersonIsInactive()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Escenario con Persona responsable inactiva");

        var campaign = await CreateCertificationCampaignForTestAsync(fixture);
        var ownerPerson = await fixture.Db.Persons
            .SingleAsync(x => x.Id == campaign.OwnerPersonId);
        ownerPerson.EmploymentStatus = "Terminated";
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Campaigns.ExecuteAsync(campaign.PublicId, "WindowsService"));

        Assert.Contains("Identidad responsable no está activa", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, await fixture.Db.CertificationCampaignRuns.CountAsync());
    }

    [Fact]
    public async Task InternalTechnicalExceptionMarksRunAndCampaignFailedWithoutPersistingSecrets()
    {
        const string password = "Novasys-Internal-Secret";
        const string token = "internal-token-value";
        var failure = $"Falló el resolvedor interno. password={password} token={token}";
        await using var fixture = await TestFixture.CreateAsync(new ThrowingCertificationScopeResolver(failure));
        await fixture.TestData.LoadAsync("Escenario con excepción técnica interna");
        var campaign = await CreateCertificationCampaignForTestAsync(fixture);
        await EnsureActiveSysUsersForCampaignOwnersAsync(fixture.Db);
        campaign = await fixture.Db.CertificationCampaigns.SingleAsync(x => x.Id == campaign.Id);
        var personPublicId = await fixture.Db.Persons
            .Select(x => x.PublicId)
            .FirstAsync();
        campaign.ScopeJson = JsonSerializer.Serialize(new
        {
            scopeDefinition = new
            {
                orientation = "OrganizationalToTechnical",
                organizationalSelection = new
                {
                    all = false,
                    dimensions = new[]
                    {
                        new
                        {
                            type = "Person",
                            includedIds = new[] { personPublicId },
                            excludedIds = Array.Empty<Guid>(),
                            includeDescendants = false
                        }
                    }
                },
                technicalSelection = new { all = true, dimensions = Array.Empty<object>() }
            }
        });
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Campaigns.ExecuteAsync(campaign.PublicId, "WindowsService"));
        Assert.Equal(failure, error.Message);

        var failedCampaign = await fixture.Db.CertificationCampaigns.AsNoTracking()
            .SingleAsync(x => x.Id == campaign.Id);
        var failedRun = await fixture.Db.CertificationCampaignRuns.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaignId == campaign.Id);
        var failedEvent = await fixture.Db.CertificationCampaignEvents.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaignRunId == failedRun.Id && x.Stage == "EvaluationFailed");

        Assert.Equal(CertificationCampaignStatuses.Failed, failedCampaign.Status);
        Assert.Equal(CertificationCampaignRunStatuses.Failed, failedCampaign.LastExecutionStatus);
        Assert.Equal(CertificationCampaignRunStatuses.Failed, failedRun.Status);
        Assert.NotNull(failedRun.FinishedAt);
        Assert.Contains("[REDACTED]", failedRun.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(password, failedRun.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(token, failedRun.ErrorMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(password, failedCampaign.LastExecutionSummaryJson, StringComparison.Ordinal);
        Assert.DoesNotContain(token, failedCampaign.LastExecutionSummaryJson, StringComparison.Ordinal);
        Assert.DoesNotContain(password, failedEvent.DetailsJson, StringComparison.Ordinal);
        Assert.DoesNotContain(token, failedEvent.DetailsJson, StringComparison.Ordinal);
        Assert.Equal(failedRun.ErrorMessage, failedEvent.Message);
        Assert.StartsWith("Falló el resolvedor interno.", failedEvent.Message, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", failedEvent.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(password, failedEvent.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(token, failedEvent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OwnerPersonFieldsReferencePerson()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var expectedReferences = new (Type EntityType, string PropertyName)[]
        {
            (typeof(SecurityMatrix), nameof(SecurityMatrix.OwnerPersonId)),
            (typeof(TechnicalPlatform), nameof(TechnicalPlatform.TechnicalOwnerPersonId)),
            (typeof(TechnicalPlatform), nameof(TechnicalPlatform.FunctionalOwnerPersonId)),
            (typeof(TechnicalPlatform), nameof(TechnicalPlatform.SecurityOwnerPersonId)),
            (typeof(BusinessApplication), nameof(BusinessApplication.FunctionalOwnerPersonId)),
            (typeof(BusinessApplication), nameof(BusinessApplication.TechnicalOwnerPersonId))
        };

        foreach (var expected in expectedReferences)
        {
            var entity = fixture.Db.Model.FindEntityType(expected.EntityType);
            Assert.Contains(entity!.GetForeignKeys(), foreignKey =>
                foreignKey.Properties.Select(property => property.Name).SequenceEqual(new[] { expected.PropertyName })
                && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        }
    }

    [Fact]
    public async Task SecurityMatrixVersionActorFieldsReferenceSysUser()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var entity = fixture.Db.Model.FindEntityType(typeof(SecurityMatrixVersion));
        var expectedProperties = new[]
        {
            nameof(SecurityMatrixVersion.SubmittedBySysUserId),
            nameof(SecurityMatrixVersion.ApprovedBySysUserId),
            nameof(SecurityMatrixVersion.PublishedBySysUserId)
        };

        Assert.NotNull(entity);
        foreach (var propertyName in expectedProperties)
        {
            Assert.Contains(entity!.GetForeignKeys(), foreignKey =>
                foreignKey.Properties.Select(property => property.Name).SequenceEqual(new[] { propertyName })
                && foreignKey.PrincipalEntityType.ClrType == typeof(SysUser)
                && foreignKey.DeleteBehavior == DeleteBehavior.NoAction);
        }
    }

    [Fact]
    public async Task AccessGovernanceActorFieldsReferenceSysUser()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var expectedReferences = new (Type EntityType, string PropertyName)[]
        {
            (typeof(AccessDeviation), nameof(AccessDeviation.AssignedSysUserId)),
            (typeof(AccessPolicyException), nameof(AccessPolicyException.ApprovedBySysUserId)),
            (typeof(AccessRemediationTask), nameof(AccessRemediationTask.ResponsibleSysUserId))
        };

        foreach (var expectedReference in expectedReferences)
        {
            var entity = fixture.Db.Model.FindEntityType(expectedReference.EntityType);
            Assert.NotNull(entity);
            Assert.Contains(entity!.GetForeignKeys(), foreignKey =>
                foreignKey.Properties.Select(property => property.Name)
                    .SequenceEqual(new[] { expectedReference.PropertyName })
                && foreignKey.PrincipalEntityType.ClrType == typeof(SysUser)
                && foreignKey.DeleteBehavior == DeleteBehavior.NoAction);
        }
    }

    [Fact]
    public async Task AccessRemediationVerifierReferencesActiveSysUser()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var entity = fixture.Db.Model.FindEntityType(typeof(AccessRemediationTask));
        Assert.Contains(entity!.GetForeignKeys(), foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AccessRemediationTask.VerifierSysUserId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(SysUser)
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction);

        var verifier = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "remediation-verifier",
            Email = "remediation-verifier@sataxis.test",
            DisplayName = "Verificador de remediaciones",
            IsActive = true
        };
        var task = new AccessRemediationTask
        {
            PublicId = Guid.NewGuid(),
            TaskNumber = "REM-VERIFY-001",
            Status = AccessRemediationStatuses.VerificationPending
        };
        fixture.Db.AddRange(verifier, task);
        await fixture.Db.SaveChangesAsync();

        var service = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService { SysUserPublicId = verifier.PublicId });

        var result = await service.VerifyByInternalIdAsync(
            task.Id,
            new AccessRemediationVerificationRequest(true, "Verificación correcta"));

        Assert.Equal(verifier.Id, result!.VerifierSysUserId);

        verifier.IsActive = false;
        var unverifiedTask = new AccessRemediationTask
        {
            PublicId = Guid.NewGuid(),
            TaskNumber = "REM-VERIFY-002",
            Status = AccessRemediationStatuses.VerificationPending
        };
        fixture.Db.AccessRemediationTasks.Add(unverifiedTask);
        await fixture.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.VerifyByInternalIdAsync(
            unverifiedTask.Id,
            new AccessRemediationVerificationRequest(true, "No debe verificarse")));
        Assert.Null(unverifiedTask.VerifierSysUserId);
        Assert.Equal(AccessRemediationStatuses.VerificationPending, unverifiedTask.Status);
    }

    [Fact]
    public async Task ApprovedAutomaticRemediationQueuesOneClosedWorkerPayload()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var task = new AccessRemediationTask
        {
            TaskNumber = "REM-QUEUE-CONTRACT",
            RemediationType = "GovernedPermissionGrant",
            RecommendedAction = "Otorgar permiso técnico",
            TechnicalPermissionId = 101,
            Status = AccessRemediationStatuses.Approved,
            RequiredApprovalCount = 1,
            ApprovalCount = 1,
            RequiresJustification = true,
            Justification = "Cambio aprobado para prueba de cola",
            IsAutomatic = true,
            IsDryRunOnly = false
        };
        fixture.Db.AccessRemediationTasks.Add(task);
        await fixture.Db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            await ChangeTaskTestActor.CreateAsync(fixture.Db),
            new ExecutionQueueService(fixture.Db));

        var queued = await service.QueueAsync(task.PublicId, new QueueAccessRemediationRequest(task.Justification));

        Assert.NotNull(queued);
        Assert.Equal(ExecutionQueueNames.IamAccess, queued!.QueueName);
        Assert.Equal(ExecutionQueueTypes.AccessRemediationExecution, queued.JobType);
        using var payload = JsonDocument.Parse(queued.PayloadJson);
        Assert.Equal(task.Id, payload.RootElement.GetProperty("accessRemediationTaskId").GetInt64());
        Assert.False(payload.RootElement.TryGetProperty("connectorId", out _));
        Assert.False(payload.RootElement.TryGetProperty("operation", out _));
        Assert.False(payload.RootElement.TryGetProperty("requestPayloadJson", out _));
        Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
        var dispatchDecision = JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(task.WorkerDispatchMetadataJson);
        Assert.NotNull(dispatchDecision);
        Assert.Equal(WorkerDispatchModes.Manual, dispatchDecision!.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatchDecision.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.QueueAsync(task.PublicId, new QueueAccessRemediationRequest(task.Justification)));
    }

    [Fact]
    public async Task ApprovalAutomaticallyQueuesEligibleTechnicalRemediationWhenEnabled()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var approver = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "automatic-remediation-approver",
            Email = "automatic-remediation-approver@sataxis.test",
            DisplayName = "Aprobador de remediación automática",
            IsActive = true
        };
        var task = new AccessRemediationTask
        {
            TaskNumber = "REM-AUTO-APPROVAL",
            Justification = "Acceso solicitado por el área",
            RemediationType = "GovernedPermissionGrant",
            RecommendedAction = "Otorgar permiso técnico",
            TechnicalPermissionId = 101,
            Status = AccessRemediationStatuses.PendingApproval,
            RequiredApprovalCount = 1,
            RequiresEvidence = true,
            IsAutomatic = true,
            IsDryRunOnly = false
        };
        await ConfigureTaskApproversAsync(fixture.Db, task, approver);
        fixture.Db.AddRange(
            task,
            Parameter(
                WorkerDispatchParameterKeys.TechnicalAccessChange,
                WorkerDispatchModes.AutomaticAfterApproval));
        await fixture.Db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService { SysUserId = approver.Id, SysUserPublicId = approver.PublicId },
            new ExecutionQueueService(fixture.Db));

        var approved = await service.ApproveByInternalIdAsync(task.Id, "Aprobación de prueba");

        Assert.NotNull(approved);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, approved!.Status);
        Assert.True(approved.RequiresEvidence);
        var queued = await fixture.Db.ExecutionQueueItems.SingleAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == task.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution);
        Assert.Equal(ExecutionQueueNames.IamAccess, queued.QueueName);
        var dispatchDecision = JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(task.WorkerDispatchMetadataJson);
        Assert.NotNull(dispatchDecision);
        Assert.Equal(WorkerDispatchGroups.TechnicalAccessChange, dispatchDecision!.Group);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatchDecision.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatchDecision.Status);
    }

    [Fact]
    public async Task ApprovalLeavesTechnicalRemediationWaitingWhenDispatchModeIsManual()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var approver = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "manual-dispatch-approver",
            Email = "manual-dispatch-approver@sataxis.test",
            DisplayName = "Aprobador de despacho manual",
            IsActive = true
        };
        var task = new AccessRemediationTask
        {
            TaskNumber = "REM-MANUAL-APPROVAL",
            Justification = "Acceso solicitado por el área",
            RemediationType = "GovernedPermissionGrant",
            RecommendedAction = "Otorgar permiso técnico",
            TechnicalPermissionId = 102,
            Status = AccessRemediationStatuses.PendingApproval,
            RequiredApprovalCount = 1,
            IsAutomatic = true
        };
        await ConfigureTaskApproversAsync(fixture.Db, task, approver);
        fixture.Db.AddRange(
            task,
            Parameter(
                WorkerDispatchParameterKeys.TechnicalAccessChange,
                WorkerDispatchModes.Manual));
        await fixture.Db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService { SysUserId = approver.Id, SysUserPublicId = approver.PublicId },
            new ExecutionQueueService(fixture.Db));

        var approved = await service.ApproveByInternalIdAsync(task.Id, "Aprobación manual de prueba");

        Assert.NotNull(approved);
        Assert.Equal(AccessRemediationStatuses.Approved, approved!.Status);
        Assert.False(await fixture.Db.ExecutionQueueItems.AnyAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == task.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution));
        var dispatchDecision = JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(task.WorkerDispatchMetadataJson);
        Assert.NotNull(dispatchDecision);
        Assert.Equal(WorkerDispatchModes.Manual, dispatchDecision!.Mode);
        Assert.Equal(WorkerDispatchStatuses.WaitingManual, dispatchDecision.Status);
    }

    [Fact]
    public async Task AutomaticTechnicalRemediationWaitsForLastApprovalAndQueuesExactlyOnce()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var firstApprover = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "automatic-dispatch-first-approver",
            Email = "automatic-dispatch-first-approver@sataxis.test",
            DisplayName = "Primer aprobador automático",
            IsActive = true
        };
        var lastApprover = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "automatic-dispatch-last-approver",
            Email = "automatic-dispatch-last-approver@sataxis.test",
            DisplayName = "Último aprobador automático",
            IsActive = true
        };
        var task = new AccessRemediationTask
        {
            TaskNumber = "REM-AUTO-TWO-APPROVALS",
            Justification = "Acceso solicitado por el área",
            RemediationType = "GovernedRoleGrant",
            RecommendedAction = "Otorgar rol técnico",
            TechnicalRoleId = 201,
            Status = AccessRemediationStatuses.PendingApproval,
            RequiredApprovalCount = 2,
            IsAutomatic = true,
            IsDryRunOnly = false
        };
        await ConfigureTaskApproversAsync(fixture.Db, task, firstApprover, lastApprover);
        fixture.Db.AddRange(
            task,
            Parameter(
                WorkerDispatchParameterKeys.TechnicalAccessChange,
                WorkerDispatchModes.AutomaticAfterApproval));
        await fixture.Db.SaveChangesAsync();
        var firstService = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService { SysUserId = firstApprover.Id, SysUserPublicId = firstApprover.PublicId },
            new ExecutionQueueService(fixture.Db));

        var partiallyApproved = await firstService.ApproveByInternalIdAsync(task.Id, "Primera aprobación");

        Assert.NotNull(partiallyApproved);
        Assert.Equal(AccessRemediationStatuses.PendingApproval, partiallyApproved!.Status);
        Assert.Equal("{}", task.WorkerDispatchMetadataJson);
        Assert.False(await fixture.Db.ExecutionQueueItems.AnyAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == task.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution));

        var lastService = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService { SysUserId = lastApprover.Id, SysUserPublicId = lastApprover.PublicId },
            new ExecutionQueueService(fixture.Db));
        var fullyApproved = await lastService.ApproveByInternalIdAsync(task.Id, "Última aprobación");

        Assert.NotNull(fullyApproved);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, fullyApproved!.Status);
        Assert.Single(await fixture.Db.ExecutionQueueItems.Where(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == task.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution).ToListAsync());
        var dispatchDecision = JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(task.WorkerDispatchMetadataJson);
        Assert.NotNull(dispatchDecision);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatchDecision!.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatchDecision.Status);
        Assert.Equal(2, dispatchDecision.ApprovalCount);
    }

    [Fact]
    public async Task AutomaticTechnicalRemediationRecordsBlockWhenOperationRequiresManualExecution()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var approver = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "blocked-dispatch-approver",
            Email = "blocked-dispatch-approver@sataxis.test",
            DisplayName = "Aprobador de despacho bloqueado",
            IsActive = true
        };
        var task = new AccessRemediationTask
        {
            TaskNumber = "REM-AUTO-MANUAL-OPERATION",
            Justification = "Revocación solicitada por el área",
            RemediationType = "GovernedPermissionRevoke",
            RecommendedAction = "Revocar permiso técnico",
            TechnicalPermissionId = 103,
            Status = AccessRemediationStatuses.PendingApproval,
            RequiredApprovalCount = 1,
            IsAutomatic = false
        };
        await ConfigureTaskApproversAsync(fixture.Db, task, approver);
        fixture.Db.AddRange(
            task,
            Parameter(
                WorkerDispatchParameterKeys.TechnicalAccessChange,
                WorkerDispatchModes.AutomaticAfterApproval));
        await fixture.Db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService { SysUserId = approver.Id, SysUserPublicId = approver.PublicId },
            new ExecutionQueueService(fixture.Db));

        var approved = await service.ApproveByInternalIdAsync(task.Id, "Aprobación de operación manual");

        Assert.NotNull(approved);
        Assert.Equal(AccessRemediationStatuses.Approved, approved!.Status);
        Assert.False(await fixture.Db.ExecutionQueueItems.AnyAsync(x =>
            x.EntityType == nameof(AccessRemediationTask)
            && x.EntityId == task.Id
            && x.JobType == ExecutionQueueTypes.AccessRemediationExecution));
        var dispatchDecision = JsonSerializer.Deserialize<WorkerDispatchDecisionDto>(task.WorkerDispatchMetadataJson);
        Assert.NotNull(dispatchDecision);
        Assert.Equal(WorkerDispatchStatuses.Blocked, dispatchDecision!.Status);
        Assert.Contains("ejecución manual externa", dispatchDecision.BlockReason);
    }

    public static TheoryData<string, string, string, string, string> GovernedAccessModelJobCases => new()
    {
        { ExecutionQueueTypes.PositionModelApplication, "Position", ExecutionOperationTypes.UpdateAttributes, "{\"name\":\"Anterior\"}", "{\"name\":\"Nuevo\"}" },
        { ExecutionQueueTypes.RoleModelApplication, "TechnicalRole", ExecutionOperationTypes.UpdateAttributes, "{\"name\":\"Anterior\"}", "{\"name\":\"Nuevo\"}" },
        { ExecutionQueueTypes.LaborRoleModelApplication, "LaborRole", ExecutionOperationTypes.ChangeTechnicalComposition, "{\"name\":\"Anterior\"}", "{\"name\":\"Nuevo\"}" },
        { ExecutionQueueTypes.PermissionModelApplication, "TechnicalPermission", ExecutionOperationTypes.UpdateAttributes, "{\"name\":\"Anterior\"}", "{\"name\":\"Nuevo\"}" },
        { ExecutionQueueTypes.AgileRoleModelApplication, "AgileRole", ExecutionOperationTypes.UpdateAttributes, "{\"name\":\"Anterior\"}", "{\"name\":\"Nuevo\"}" },
        { ExecutionQueueTypes.AgileStructureModelApplication, "AgileTribe", ExecutionOperationTypes.UpdateAttributes, "{\"name\":\"Anterior\"}", "{\"name\":\"Nuevo\"}" },
        { ExecutionQueueTypes.PersonAgileRoleAssignmentApplication, "PersonAgileRoleAssignment", ExecutionOperationTypes.AssignRelation, "{}", "{\"structureType\":\"Chapter\",\"isActive\":true}" },
        { ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval, "PersonAgileRoleAssignment", ExecutionOperationTypes.RemoveRelation, "{\"structureType\":\"Chapter\",\"isActive\":true}", "{\"structureType\":\"Chapter\",\"isActive\":false}" },
        { ExecutionQueueTypes.AgilePersonLifecycle, "Person", ExecutionOperationTypes.Deactivate, "{\"isActive\":true}", "{\"isActive\":false}" },
        { ExecutionQueueTypes.OrganizationUnitPositionLifecycle, "OrganizationUnitPosition", ExecutionOperationTypes.Delete, "{\"isDeleted\":false}", "{\"isDeleted\":true}" },
        { ExecutionQueueTypes.FormalOrganizationLifecycle, "OrganizationUnitType", ExecutionOperationTypes.Delete, "{\"isDeleted\":false}", "{\"isDeleted\":true}" },
        { ExecutionQueueTypes.TechnicalCatalogLifecycle, "TechnicalPlatform", ExecutionOperationTypes.Delete, "{\"isDeleted\":false}", "{\"isDeleted\":true}" },
        { ExecutionQueueTypes.OperationalCatalogLifecycle, "BusinessProcess", ExecutionOperationTypes.Delete, "{\"isDeleted\":false}", "{\"isDeleted\":true}" },
        { ExecutionQueueTypes.AccessModelReconciliation, "Person", ExecutionOperationTypes.Activate, "{\"isActive\":false}", "{\"isActive\":true}" }
    };

    [Theory]
    [MemberData(nameof(GovernedAccessModelJobCases))]
    public async Task EveryGovernedAccessModelJobWithoutApprovalsQueuesWhenDispatchModeIsAutomatic(
        string jobType,
        string entityType,
        string operationType,
        string beforeJson,
        string afterJson)
    {
        await using var fixture = await TestFixture.CreateAsync();
        fixture.Db.SystemParameters.Add(Parameter(
            WorkerDispatchParameterKeys.AccessModelChange,
            WorkerDispatchModes.AutomaticAfterApproval));
        await fixture.Db.SaveChangesAsync();
        var service = new AccessChangeTaskApplicationService(
            fixture.Db,
            new TestCurrentSysUserService(),
            executionQueue: new ExecutionQueueService(fixture.Db));

        await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            entityType,
            5001,
            jobType,
            operationType,
            "Aplicar cambio gobernado sin aprobaciones",
            "Prueba transversal de despacho automático",
            beforeJson,
            afterJson,
            Array.Empty<long>()));

        var item = await fixture.Db.ExecutionQueueItems.SingleAsync(x =>
            x.JobType == jobType
            && x.EntityType == entityType
            && x.EntityId == 5001);
        Assert.Equal(ExecutionQueueStatuses.Queued, item.Status);
        using var result = JsonDocument.Parse(item.ResultJson);
        var dispatchDecision = result.RootElement.GetProperty("workerDispatch")
            .Deserialize<WorkerDispatchDecisionDto>();
        Assert.NotNull(dispatchDecision);
        Assert.Equal(WorkerDispatchGroups.AccessModelChange, dispatchDecision!.Group);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatchDecision.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatchDecision.Status);
        Assert.Equal(0, dispatchDecision.RequiredApprovalCount);

        var listed = await service.ListAsync(1, 100, search: null, status: null);
        var publicTask = Assert.Single(listed.Items.Where(x => x.Id == item.PublicId));
        Assert.NotNull(publicTask.WorkerDispatch);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, publicTask.WorkerDispatch!.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, publicTask.WorkerDispatch.Status);
        Assert.NotNull(publicTask.DecisionCapability);
        Assert.False(publicTask.DecisionCapability!.CanApply);
        Assert.False(publicTask.DecisionCapability.CanSchedule);
    }

    [Fact]
    public async Task PersonDeactivationQueuesItsAgileLifecycleAutomaticallyAndKeepsInternalStateSeparate()
    {
        await using var fixture = await TestFixture.CreateAsync();
        fixture.Db.SystemParameters.Add(Parameter(
            WorkerDispatchParameterKeys.AccessModelChange,
            WorkerDispatchModes.AutomaticAfterApproval));
        var person = new Person
        {
            EmployeeNumber = "PERSON-AUTO-DISPATCH",
            FirstName = "Persona",
            LastName = "Despacho automático",
            Email = "person.auto.dispatch@example.invalid",
            EmploymentStatus = "Active"
        };
        fixture.Db.Persons.Add(person);
        await fixture.Db.SaveChangesAsync();
        var update = JsonSerializer.Deserialize<Person>(JsonSerializer.Serialize(person))!;
        update.EmploymentStatus = "Inactive";
        var service = new AccessChangeTaskApplicationService(
            fixture.Db,
            new TestCurrentSysUserService(),
            executionQueue: new ExecutionQueueService(fixture.Db));

        var response = await service.UpdatePersonByInternalIdAsync(person.Id, update);

        Assert.Equal(UseCaseHttpStatus.Accepted, response.Status);
        Assert.Equal(
            "Active",
            await fixture.Db.Persons.Where(x => x.Id == person.Id).Select(x => x.EmploymentStatus).SingleAsync());
        var task = await fixture.Db.ExecutionQueueItems.SingleAsync(x =>
            x.JobType == ExecutionQueueTypes.AgilePersonLifecycle
            && x.EntityType == nameof(Person)
            && x.EntityId == person.Id
            && x.OperationType == ExecutionOperationTypes.Deactivate);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        using var result = JsonDocument.Parse(task.ResultJson);
        Assert.Equal(
            WorkerDispatchModes.AutomaticAfterApproval,
            result.RootElement.GetProperty("workerDispatch").GetProperty("mode").GetString());
        Assert.Equal(
            WorkerDispatchStatuses.Queued,
            result.RootElement.GetProperty("workerDispatch").GetProperty("status").GetString());
    }

    [Fact]
    public async Task AccessModelChangeWithoutApprovalsWaitsWhenDispatchModeIsManual()
    {
        await using var fixture = await TestFixture.CreateAsync();
        fixture.Db.SystemParameters.Add(Parameter(
            WorkerDispatchParameterKeys.AccessModelChange,
            WorkerDispatchModes.Manual));
        await fixture.Db.SaveChangesAsync();
        var service = new AccessChangeTaskApplicationService(
            fixture.Db,
            new TestCurrentSysUserService(),
            executionQueue: new ExecutionQueueService(fixture.Db));

        await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            "TechnicalRole",
            5002,
            ExecutionQueueTypes.RoleModelApplication,
            ExecutionOperationTypes.UpdateAttributes,
            "Actualizar Rol Técnico con despacho manual",
            "Prueba de despacho manual",
            "{\"name\":\"Anterior\"}",
            "{\"name\":\"Nuevo\"}",
            Array.Empty<long>()));

        var item = await fixture.Db.ExecutionQueueItems.SingleAsync(x =>
            x.JobType == ExecutionQueueTypes.RoleModelApplication
            && x.EntityType == "TechnicalRole"
            && x.EntityId == 5002);
        Assert.Equal(ExecutionQueueStatuses.Paused, item.Status);
        using var result = JsonDocument.Parse(item.ResultJson);
        var dispatchDecision = result.RootElement.GetProperty("workerDispatch")
            .Deserialize<WorkerDispatchDecisionDto>();
        Assert.NotNull(dispatchDecision);
        Assert.Equal(WorkerDispatchGroups.AccessModelChange, dispatchDecision!.Group);
        Assert.Equal(WorkerDispatchModes.Manual, dispatchDecision.Mode);
        Assert.Equal(WorkerDispatchStatuses.WaitingManual, dispatchDecision.Status);
        Assert.Equal(0, dispatchDecision.RequiredApprovalCount);
    }

    [Theory]
    [MemberData(nameof(GovernedAccessModelJobCases))]
    public async Task EveryAutomaticGovernedAccessModelJobWaitsForLastApprovalAndQueuesTheExistingTask(
        string jobType,
        string entityType,
        string operationType,
        string beforeJson,
        string afterJson)
    {
        await using var fixture = await TestFixture.CreateAsync();
        fixture.Db.SystemParameters.Add(Parameter(
            WorkerDispatchParameterKeys.AccessModelChange,
            WorkerDispatchModes.AutomaticAfterApproval));
        var selfApproval = await fixture.Db.SystemParameters.FirstOrDefaultAsync(x =>
            x.Key == GovernanceParameterKeys.AllowRequesterSelfApproval);
        if (selfApproval is null)
        {
            fixture.Db.SystemParameters.Add(Parameter(
                GovernanceParameterKeys.AllowRequesterSelfApproval,
                "true"));
        }
        else
        {
            selfApproval.Value = "true";
        }
        var businessScope = ModelBusinessActionScopes.Resolve(new(entityType, operationType), structureType: "Chapter");
        var testPolicy = new ActionGovernancePolicy
        {
            Code = $"TEST-DISPATCH-{jobType}",
            Name = "Política de dos aprobaciones para probar el despacho transversal",
            EntityType = businessScope.EntityType,
            OperationType = businessScope.OperationType,
            ExecutionMode = ActionExecutionModes.Governed,
            RequiredApprovalCount = 2,
            Status = GovernancePolicyStatuses.Active
        };
        var approverRoleId = await fixture.Db.SysRoles
            .Where(x => x.Code == SysRoleCodes.SuperAdministrator)
            .Select(x => x.Id)
            .SingleAsync();
        var secondApprover = new SysUser
        {
            Username = "dispatch-matrix-approver",
            DisplayName = "Segundo aprobador de prueba",
            IsActive = true
        };
        fixture.Db.SysUsers.Add(secondApprover);
        await fixture.Db.SaveChangesAsync();
        fixture.Db.SysUserRoles.Add(new SysUserRole
        {
            SysUserId = secondApprover.Id,
            SysRoleId = approverRoleId
        });
        var firstApprover = await fixture.Db.SysUsers.SingleAsync(user => user.Username == "admin");
        testPolicy.ApprovalLevels = [new() { UserId = firstApprover.PublicId }, new() { UserId = secondApprover.PublicId }];
        fixture.Db.ActionGovernancePolicies.Add(testPolicy);
        await fixture.Db.SaveChangesAsync();
        await EnsureApprovalResourceAsync(fixture.Db, entityType, 5003);
        var creationService = new AccessChangeTaskApplicationService(
            fixture.Db,
            new TestCurrentSysUserService(),
            executionQueue: new ExecutionQueueService(fixture.Db));
        await creationService.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            entityType,
            5003,
            jobType,
            operationType,
            "Aplicar cambio gobernado con dos aprobaciones",
            "Prueba de aprobaciones acumuladas",
            beforeJson,
            afterJson,
            Array.Empty<long>()));
        var item = await fixture.Db.ExecutionQueueItems.SingleAsync(x =>
            x.JobType == jobType
            && x.EntityType == entityType
            && x.EntityId == 5003);
        var frozenPayload = JsonNode.Parse(item.PayloadJson)!.AsObject();
        frozenPayload["requiredApprovalCount"] = 2;
        item.PayloadJson = frozenPayload.ToJsonString();
        await fixture.Db.SaveChangesAsync();

        var firstService = new AccessChangeTaskApplicationService(
            fixture.Db,
            new TestCurrentSysUserService { SysUserId = firstApprover.Id, SysUserPublicId = firstApprover.PublicId },
            executionQueue: new ExecutionQueueService(fixture.Db));
        await firstService.ApproveAsync(item.PublicId, new AccessChangeApprovalDecisionRequest("Primera aprobación"));

        Assert.Equal(ExecutionQueueStatuses.Paused, item.Status);
        using (var partialResult = JsonDocument.Parse(item.ResultJson))
        {
            Assert.Equal(1, partialResult.RootElement.GetProperty("approvalCount").GetInt32());
            Assert.False(partialResult.RootElement.TryGetProperty("workerDispatch", out _));
        }

        var lastService = new AccessChangeTaskApplicationService(
            fixture.Db,
            new TestCurrentSysUserService { SysUserId = secondApprover.Id, SysUserPublicId = secondApprover.PublicId },
            executionQueue: new ExecutionQueueService(fixture.Db));
        await lastService.ApproveAsync(item.PublicId, new AccessChangeApprovalDecisionRequest("Última aprobación"));

        Assert.Equal(ExecutionQueueStatuses.Queued, item.Status);
        Assert.Single(await fixture.Db.ExecutionQueueItems.Where(x =>
            x.JobType == jobType
            && x.EntityType == entityType
            && x.EntityId == 5003).ToListAsync());
        using var finalResult = JsonDocument.Parse(item.ResultJson);
        var dispatchDecision = finalResult.RootElement.GetProperty("workerDispatch")
            .Deserialize<WorkerDispatchDecisionDto>();
        Assert.NotNull(dispatchDecision);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatchDecision!.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatchDecision.Status);
        Assert.Equal(2, dispatchDecision.ApprovalCount);
        Assert.Equal(2, dispatchDecision.RequiredApprovalCount);
    }

    [Fact]
    public async Task AccessRemediationSelfApprovalFreezesTheSharedSettingAtCreation()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var requester = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "remediation-requester",
            DisplayName = "Solicitante y aprobador",
            IsActive = true
        };
        var task = new AccessRemediationTask
        {
            TaskNumber = "REM-SELF-APPROVAL",
            Justification = "Revisión solicitada por el área",
            RemediationType = "ManualReview",
            RecommendedAction = "Revisar acceso",
            Status = AccessRemediationStatuses.PendingApproval,
            RequiredApprovalCount = 1
        };
        var otherApprover = new SysUser { PublicId = Guid.NewGuid(), Username = "remediation-other-approver",
            DisplayName = "Otro aprobador", IsActive = true };
        fixture.Db.SysUsers.Add(requester);
        await ConfigureTaskApproversAsync(fixture.Db, task, otherApprover);
        task.CreatedBySysUserId = requester.Id;
        fixture.Db.Add(task);
        await fixture.Db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(
            fixture.Db,
            new NullAuditWriter(),
            new RejectingAccessImpactService(),
            new TestCurrentSysUserService { SysUserPublicId = requester.PublicId, SysUserId = requester.Id });

        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ApproveByInternalIdAsync(task.Id, string.Empty));
        Assert.Contains("no puede aprobar ni rechazar su propia solicitud", blocked.Message, StringComparison.Ordinal);

        fixture.Db.SystemParameters.Add(Parameter(GovernanceParameterKeys.AllowRequesterSelfApproval, "true"));
        await fixture.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ApproveByInternalIdAsync(task.Id, string.Empty));
        var newTask = await service.CreateAsync(new CreateAccessRemediationRequest(
            null, null, null, "ManualReview", "Revisar una nueva solicitud"));
        await ConfigureTaskApproversAsync(fixture.Db, newTask, requester);
        newTask.CreatedBySysUserId = requester.Id;
        newTask.RequiredApprovalCount = 1;
        newTask.Justification = "Nueva revisión solicitada por el área";
        newTask.Status = AccessRemediationStatuses.PendingApproval;
        Assert.True(newTask.AllowRequesterSelfApproval);
        var setting = await fixture.Db.SystemParameters.SingleAsync(x => x.Key == GovernanceParameterKeys.AllowRequesterSelfApproval);
        setting.Value = "false";
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();
        var approved = await service.ApproveByInternalIdAsync(newTask.Id, string.Empty);

        Assert.NotNull(approved);
        Assert.Equal(AccessRemediationStatuses.Approved, approved!.Status);
        Assert.Equal(1, approved.ApprovalCount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task LaborRoleTechnicalCompositionCreatesOneAtomicParentTask()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Prueba de secuencia estable del Rol Laboral");
            var audit = new NullAuditWriter();
            var admin = await fixture.Db.SysUsers.AsNoTracking().FirstAsync(x => x.Username == "admin");
            var taskService = new AccessChangeTaskApplicationService(
                fixture.Db,
                new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var population = new AccessImpactPopulationQuery(fixture.Db);
            var relationships = new FormalOrganizationRelationshipLifecycleService(
                fixture.Db,
                audit,
                taskService,
                population,
                null!);
            var service = new LaborRoleModelService(
                fixture.Db,
                new TechnicalAccessCatalogService(fixture.Db),
                audit,
                taskService,
                population,
                relationships);
            var cajero = await fixture.Db.LaborRoles.AsNoTracking().SingleAsync(x => x.Code == "RLAB_CAJERO");
            var gerentePermission = await fixture.Db.TechnicalPermissions.AsNoTracking()
                .Where(x => x.Code == TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix + "Rol_Gerente")
                .Select(x => new { x.Id, x.PublicId })
                .SingleAsync();
            var initial = await service.GetAsync(cajero.PublicId) ?? throw new InvalidOperationException("No se encontró el Rol Laboral Cajero.");
            Assert.Equal(8, Convert.FromBase64String(initial.RowVersion).Length);
            var initialPermissionIds = initial.TechnicalPermissions.Select(x => x.Id).OrderBy(x => x).ToArray();

            var requested = await service.SaveAsync(cajero.PublicId, new SaveLaborRoleModelRequest(
                initial.Code,
                initial.Name,
                initial.Description,
                initial.Criticality,
                initial.Status,
                initial.TechnicalRoles.Select(x => x.Id).ToArray(),
                initialPermissionIds.Append(gerentePermission.PublicId).Distinct().OrderBy(x => x).ToArray(),
                initial.RowVersion,
                "Agregar permiso para probar la secuencia"));
            fixture.Db.ChangeTracker.Clear();
            var queueItems = await fixture.Db.ExecutionQueueItems.AsNoTracking()
                .Where(x => x.EntityType == nameof(LaborRole)
                            && x.EntityId == cajero.Id
                            && x.JobType == ExecutionQueueTypes.LaborRoleModelApplication)
                .OrderBy(x => x.EntitySequence)
                .ToArrayAsync();
            var task = Assert.Single(queueItems);
            Assert.Equal(ExecutionOperationTypes.ChangeTechnicalComposition, task.OperationType);
            Assert.True(requested.ModelChangePending);
            Assert.DoesNotContain(gerentePermission.PublicId, requested.TechnicalPermissions.Select(x => x.Id));
            Assert.False(await fixture.Db.LaborRoleTechnicalPermissionRequirements.AsNoTracking()
                .AnyAsync(x => x.LaborRoleId == cajero.Id
                               && x.TechnicalPermissionId == gerentePermission.Id));
            var snapshots = await fixture.Db.AccessChangeEntitySnapshots.AsNoTracking()
                .Where(x => queueItems.Select(item => item.Id).Contains(x.ExecutionQueueItemId))
                .OrderBy(x => x.ExecutionQueueItemId)
                .ToArrayAsync();
            var snapshot = Assert.Single(snapshots);
            Assert.NotEqual(snapshot.BeforeJson, snapshot.AfterJson);
        });

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task LaborRoleTechnicalCompositionPhysicallyReplacesRequirementsAndReconcilesTheCurrentPopulation()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Prueba de aplicación atómica de composición técnica");
            await ConfigureAutomaticExistingAccountLinkingAsync(fixture.Db);
            var audit = new NullAuditWriter();
            var catalog = new TechnicalAccessCatalogService(fixture.Db);
            var population = new AccessImpactPopulationQuery(fixture.Db);
            var role = await fixture.Db.LaborRoles.AsNoTracking().SingleAsync(x => x.Code == "RLAB_CAJERO");
            var relationships = new FormalOrganizationRelationshipLifecycleService(
                fixture.Db,
                audit,
                new AccessChangeTaskApplicationService(fixture.Db, new TestCurrentSysUserService()),
                population,
                null!);
            var modelService = new LaborRoleModelService(
                fixture.Db,
                catalog,
                audit,
                new AccessChangeTaskApplicationService(fixture.Db, new TestCurrentSysUserService()),
                population,
                relationships);
            var current = await modelService.GetAsync(role.PublicId)
                ?? throw new InvalidOperationException("No se encontró el Rol Laboral Cajero.");
            var removedPermission = Assert.Single(current.TechnicalPermissions.Take(1));
            var removedRequirementId = await fixture.Db.LaborRoleTechnicalPermissionRequirements
                .Where(x => x.LaborRoleId == role.Id && x.TechnicalPermissionId == removedPermission.InternalId)
                .Select(x => x.Id)
                .SingleAsync();
            var addedPermission = await fixture.Db.TechnicalPermissions.AsNoTracking()
                .SingleAsync(x => x.Code == TestDataScenarioPolicy.ActiveDirectoryPermissionPrefix + "Rol_Gerente");
            Assert.DoesNotContain(addedPermission.PublicId, current.TechnicalPermissions.Select(x => x.Id));

            var staleRequirement = new LaborRoleTechnicalPermissionRequirement
            {
                LaborRoleId = role.Id,
                TechnicalPermissionId = addedPermission.Id,
                IsDeleted = true,
                DeletedAt = DateTimeOffset.UtcNow
            };
            fixture.Db.LaborRoleTechnicalPermissionRequirements.Add(staleRequirement);
            await fixture.Db.SaveChangesAsync();
            var staleRequirementId = staleRequirement.Id;
            current = (await modelService.GetAsync(role.PublicId))!;

            var addedCatalogItem = Assert.Single(
                await catalog.GetTechnicalPermissionsByPublicIdsAsync(new[] { addedPermission.PublicId }));
            var proposed = current with
            {
                TechnicalPermissions = current.TechnicalPermissions
                    .Where(x => x.Id != removedPermission.Id)
                    .Append(addedCatalogItem)
                    .OrderBy(x => x.Id)
                    .ToArray()
            };
            var currentPopulation = await population.GetForLaborRoleByInternalIdAsync(role.Id);
            var personId = Assert.Single(currentPopulation!.PersonIds.Take(1));
            var effectiveAccess = new EffectiveAccessCalculationService(fixture.Db);
            var accountAccess = new ApplicationConnectorAccountRecipientAccessService(
                fixture.Db,
                effectiveAccess,
                new AccessGovernancePolicyService(fixture.Db),
                audit);
            var impact = new AccessImpactService(
                fixture.Db,
                audit,
                effectiveAccess,
                new PassThroughSecretProtector(),
                accountAccess);

            await ApplyProposal(proposed);
            await impact.ReconcilePersonAccessByInternalIdAsync(
                personId,
                new AccessImpactRequest(
                    Execute: false,
                    DryRun: true,
                    Reason: "Aplicar paquete técnico de prueba",
                    IdempotencyKey: $"labor-role-composition-test:{personId}"));

            var generatedGrantTask = await fixture.Db.AccessRemediationTasks.IgnoreQueryFilters()
                .SingleAsync(x => !x.IsDeleted
                                  && x.PersonId == personId
                                  && x.TechnicalPermissionId == addedPermission.Id
                                  && x.RemediationType == "GovernedPermissionGrant");
            Assert.Contains(generatedGrantTask.Status, new[]
            {
                AccessRemediationStatuses.Created,
                AccessRemediationStatuses.PendingApproval,
                AccessRemediationStatuses.Approved,
                AccessRemediationStatuses.PendingExecution
        });
        Assert.False(await fixture.Db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters()
            .AnyAsync(x => x.Id == removedRequirementId));
        var preservedDeletedRequirement = await fixture.Db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(x => x.Id == staleRequirementId);
        Assert.True(preservedDeletedRequirement.IsDeleted);
        Assert.Equal(staleRequirement.DeletedAt, preservedDeletedRequirement.DeletedAt);
        var createdRequirement = await fixture.Db.LaborRoleTechnicalPermissionRequirements.AsNoTracking()
            .SingleAsync(x => x.LaborRoleId == role.Id && x.TechnicalPermissionId == addedPermission.Id && !x.IsDeleted);
        Assert.NotEqual(staleRequirementId, createdRequirement.Id);
        Assert.False(createdRequirement.IsDeleted);

        await ApplyProposal(current);
        await impact.ReconcilePersonAccessByInternalIdAsync(
            personId,
            new AccessImpactRequest(
                Execute: false,
                DryRun: true,
                Reason: "Revertir paquete técnico de prueba",
                IdempotencyKey: $"labor-role-composition-reversal-test:{personId}"));
            Assert.Equal(AccessRemediationStatuses.Cancelled, await fixture.Db.AccessRemediationTasks.AsNoTracking()
                .Where(x => x.Id == generatedGrantTask.Id).Select(x => x.Status).SingleAsync());
        var remainingAddedRequirements = await fixture.Db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.LaborRoleId == role.Id && x.TechnicalPermissionId == addedPermission.Id).ToArrayAsync();
        var remainingDeletedRequirement = Assert.Single(remainingAddedRequirements);
        Assert.Equal(staleRequirementId, remainingDeletedRequirement.Id);
        Assert.True(remainingDeletedRequirement.IsDeleted);
        Assert.Equal(staleRequirement.DeletedAt, remainingDeletedRequirement.DeletedAt);
        Assert.True(await fixture.Db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters()
            .AnyAsync(x => x.LaborRoleId == role.Id
                           && x.TechnicalPermissionId == removedPermission.InternalId
                           && !x.IsDeleted));
        async Task ApplyProposal(SATAxis.Application.LaborRoles.LaborRoleModelReadModel desired)
        {
            var fresh = (await modelService.GetAsync(role.PublicId))!;
            var saved = await modelService.SaveAsync(role.PublicId,
                SATAxis.Application.LaborRoles.PutLaborRoleModelRequest.From(desired with { RowVersion = fresh.RowVersion }).ToSaveRequest());
            var task = await fixture.Db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
            task.Status = ExecutionQueueStatuses.Running;
            await fixture.Db.SaveChangesAsync();
            var snapshot = await fixture.Db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
            await impact.ApplyLaborRoleModelChangeByInternalIdAsync(role.Id, snapshot.AfterJson, task.Id);
            fixture.Db.ChangeTracker.Clear();
            task = await fixture.Db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            task.Status = ExecutionQueueStatuses.Completed;
            await fixture.Db.SaveChangesAsync();
        }
        });
    }

    [Fact]
    public async Task AccessChangeTaskListUsesPublicQueueIdsAndRemovesInternalIdsFromJson()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var predecessor = new ExecutionQueueItem
        {
            PublicId = Guid.Parse("11111111-1111-4111-8111-111111111111"),
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Completed,
            EntityType = nameof(LaborRole),
            EntityId = 41,
            ProgressMessage = "Cambio anterior"
        };
        fixture.Db.Add(predecessor);
        await fixture.Db.SaveChangesAsync();

        var publicRoleId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        var item = new ExecutionQueueItem
        {
            PublicId = Guid.Parse("33333333-3333-4333-8333-333333333333"),
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Paused,
            EntityType = nameof(LaborRole),
            EntityId = 42,
            EntitySequence = 2,
            PredecessorExecutionQueueItemId = predecessor.Id,
            ProgressMessage = "Contrato público",
            CorrelationId = "public-contract",
            PayloadJson = JsonSerializer.Serialize(new
            {
                entityId = 42,
                personIds = new long[] { 7, 8 },
                publicRoleId,
                role = new { id = 99, name = "Rol interno" }
            }),
            ResultJson = JsonSerializer.Serialize(new
            {
                approved = true,
                approvedBySysUserId = 12,
                approvedByPublicId = publicRoleId
            })
        };
        fixture.Db.Add(item);
        await fixture.Db.SaveChangesAsync();

        var service = new AccessChangeTaskApplicationService(
            fixture.Db,
            new TestCurrentSysUserService());

        var page = await service.ListAsync(1, 10, "public-contract", null);
        var dto = Assert.Single(page.Items);
        using var payload = JsonDocument.Parse(dto.PayloadJson);
        using var result = JsonDocument.Parse(dto.ResultJson);

        Assert.Equal(item.PublicId, dto.Id);
        Assert.Equal(predecessor.PublicId, dto.PredecessorExecutionQueueItemId);
        Assert.False(payload.RootElement.TryGetProperty("entityId", out _));
        Assert.False(payload.RootElement.TryGetProperty("personIds", out _));
        Assert.False(payload.RootElement.GetProperty("role").TryGetProperty("id", out _));
        Assert.Equal(publicRoleId, payload.RootElement.GetProperty("publicRoleId").GetGuid());
        Assert.False(result.RootElement.TryGetProperty("approvedBySysUserId", out _));
        Assert.Equal(publicRoleId, result.RootElement.GetProperty("approvedByPublicId").GetGuid());
        Assert.DoesNotContain("InternalId", JsonSerializer.Serialize(dto), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AccessChangeTaskListOrdersHistoryNewestFirstAndPendingWorkOldestFirst()
    {
        await using var fixture = await TestFixture.CreateAsync();
        var reference = new DateTimeOffset(2026, 8, 27, 12, 0, 0, TimeSpan.Zero);
        var completedOlder = new ExecutionQueueItem
        {
            PublicId = Guid.Parse("44444444-4444-4444-8444-444444444441"),
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Completed,
            CreatedAt = reference.AddMinutes(-4),
            AvailableAt = reference.AddMinutes(-4)
        };
        var pendingNewer = new ExecutionQueueItem
        {
            PublicId = Guid.Parse("44444444-4444-4444-8444-444444444442"),
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Paused,
            CreatedAt = reference.AddMinutes(-3),
            AvailableAt = reference.AddMinutes(-1)
        };
        var pendingOlder = new ExecutionQueueItem
        {
            PublicId = Guid.Parse("44444444-4444-4444-8444-444444444443"),
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Paused,
            CreatedAt = reference.AddMinutes(-2),
            AvailableAt = reference.AddMinutes(-2)
        };
        var completedNewest = new ExecutionQueueItem
        {
            PublicId = Guid.Parse("44444444-4444-4444-8444-444444444444"),
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Completed,
            CreatedAt = reference,
            AvailableAt = reference
        };
        fixture.Db.AddRange(completedOlder, pendingNewer, pendingOlder, completedNewest);
        await fixture.Db.SaveChangesAsync();

        var service = new AccessChangeTaskApplicationService(fixture.Db, new TestCurrentSysUserService());

        var history = await service.ListAsync(1, 10, null, null);
        Assert.Equal(
            new[] { completedNewest.PublicId, pendingOlder.PublicId, pendingNewer.PublicId, completedOlder.PublicId },
            history.Items.Select(x => x.Id));

        var pending = await service.ListAsync(1, 10, null, ExecutionQueueStatuses.Paused);
        Assert.Equal(
            new[] { pendingOlder.PublicId, pendingNewer.PublicId },
            pending.Items.Select(x => x.Id));
    }

    [Fact]
    public async Task GovernedEntityChangesRejectIncompatibleSnapshotContracts()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Prueba de contrato de fotografías gobernadas");
        var admin = await fixture.Db.SysUsers.AsNoTracking().FirstAsync(x => x.Username == "admin");
        var service = new AccessChangeTaskApplicationService(
            fixture.Db,
            new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });

        var incompatibleShape = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            ModelActionExecutionPolicies.PositionEntityType,
            901,
            ExecutionQueueTypes.LaborRoleModelApplication,
            ExecutionOperationTypes.UpdateAttributes,
            "Probar fotografías incompatibles",
            "Prueba automática",
            "{\"Id\":901,\"Code\":\"ANTES\"}",
            "{\"Id\":901,\"Name\":\"DESPUES\"}",
            Array.Empty<long>()));
        var emptyDeleteTarget = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            ModelActionExecutionPolicies.PositionEntityType,
            902,
            ExecutionQueueTypes.LaborRoleModelApplication,
            ExecutionOperationTypes.Delete,
            "Probar fotografía de baja vacía",
            "Prueba automática",
            "{\"Id\":902,\"IsDeleted\":false}",
            "{}",
            Array.Empty<long>()));
        var firstContract = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            ModelActionExecutionPolicies.PositionEntityType,
            903,
            ExecutionQueueTypes.LaborRoleModelApplication,
            ExecutionOperationTypes.Create,
            "Crear contrato de referencia",
            "Prueba automática",
            "{}",
            "{\"Id\":903,\"Code\":\"BASE\",\"IsDeleted\":false}",
            Array.Empty<long>()));
        var incompatibleContinuity = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            ModelActionExecutionPolicies.PositionEntityType,
            903,
            ExecutionQueueTypes.LaborRoleModelApplication,
            ExecutionOperationTypes.UpdateAttributes,
            "Cambiar contrato entre tareas",
            "Prueba automática",
            "{\"Id\":903,\"Name\":\"BASE\",\"IsDeleted\":false}",
            "{\"Id\":903,\"Name\":\"NUEVO\",\"IsDeleted\":false}",
            Array.Empty<long>()));
        var heterogeneousContinuity = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            ModelActionExecutionPolicies.PositionEntityType,
            903,
            ExecutionQueueTypes.FormalOrganizationLifecycle,
            ExecutionOperationTypes.Delete,
            "Cambiar de contrato para una baja revalidada",
            "Prueba automática",
            "{\"PublicId\":\"10000000-0000-4000-8000-000000000903\",\"IsDeleted\":false}",
            "{\"PublicId\":\"10000000-0000-4000-8000-000000000903\",\"IsDeleted\":true}",
            Array.Empty<long>()));

        Assert.Equal(UseCaseHttpStatus.BadRequest, incompatibleShape.Status);
        Assert.Equal(UseCaseHttpStatus.BadRequest, emptyDeleteTarget.Status);
        Assert.Equal(UseCaseHttpStatus.Created, firstContract.Status);
        Assert.Equal(UseCaseHttpStatus.BadRequest, incompatibleContinuity.Status);
        Assert.Equal(UseCaseHttpStatus.Created, heterogeneousContinuity.Status);
        Assert.Equal(2, await fixture.Db.ExecutionQueueItems.AsNoTracking()
            .CountAsync(x => x.EntityType == ModelActionExecutionPolicies.PositionEntityType));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task RevertingTechnicalRoleModelRestoresTheStableSnapshot()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Prueba de reversión completa del Rol Técnico");
            var audit = new NullAuditWriter();
            var admin = await fixture.Db.SysUsers.AsNoTracking().FirstAsync(x => x.Username == "admin");
            var taskService = new AccessChangeTaskApplicationService(
                fixture.Db,
                new TestCurrentSysUserService { SysUserPublicId = admin.PublicId });
            var modelService = new TechnicalAccessModelService(
                fixture.Db,
                new TechnicalAccessCatalogService(fixture.Db),
                audit,
                taskService,
                new EmptyAccessImpactPopulationQuery());
            TechnicalRoleModelReadModel? initial = null;
            foreach (var roleId in await fixture.Db.TechnicalRoles.AsNoTracking()
                         .Where(x => !x.IsDeleted)
                         .OrderBy(x => x.Id)
                         .Select(x => x.PublicId)
                         .ToArrayAsync())
            {
                var candidate = await modelService.GetTechnicalRoleAsync(roleId);
                if (candidate is { RoleRelations.Count: > 0 })
                {
                    initial = candidate;
                    break;
                }
            }
            initial ??= await modelService.GetTechnicalRoleAsync(
                await fixture.Db.TechnicalRoles.AsNoTracking().OrderBy(x => x.Id).Select(x => x.PublicId).FirstAsync());
            Assert.NotNull(initial);
            Assert.Equal(8, Convert.FromBase64String(initial.RowVersion).Length);
            var reducedRelations = (initial.RoleRelations ?? Array.Empty<TechnicalRoleRelationModel>())
                .Skip(1)
                .ToArray();

            await modelService.SaveTechnicalRoleAsync(initial.Id, new SaveTechnicalRoleModelRequest(
                initial.Code,
                initial.Name + " temporal",
                initial.BusinessApplicationId,
                initial.ConnectorId,
                initial.Description,
                initial.Criticality,
                initial.Status,
                initial.TechnicalPermissions.Select(x => x.Id).ToArray(),
                initial.RowVersion,
                "Modificar el Rol Técnico para probar su reversión",
                initial.MaterializationMode,
                initial.DefaultTargetScope,
                initial.TechnicalAccessResourceId,
                PutTechnicalRoleResourceRequest.From(initial.Resource),
                reducedRelations,
                initial.Operations));
            var task = await fixture.Db.ExecutionQueueItems.AsNoTracking()
                .Where(x => x.EntityType == nameof(TechnicalRole)
                            && x.EntityId == initial.InternalId
                            && x.JobType == ExecutionQueueTypes.RoleModelApplication)
                .OrderByDescending(x => x.Id)
                .FirstAsync();

            var reverted = await taskService.RevertAsync(task.PublicId);
            fixture.Db.ChangeTracker.Clear();
            var restored = await modelService.GetTechnicalRoleAsync(initial.Id);

            Assert.Equal(UseCaseHttpStatus.Ok, reverted.Status);
            Assert.NotNull(restored);
            Assert.Equal(AccessChangeSnapshotJson.Serialize(initial), AccessChangeSnapshotJson.Serialize(restored));
        });

    [Fact]
    public async Task OnlyAssignedVerifierOrAdministratorCanVerifyCompleteRun()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Escenario de control del certificador asignado");
        var campaign = await CreateCertificationCampaignForTestAsync(fixture);
        await EnsureActiveSysUsersForCampaignOwnersAsync(fixture.Db);
        var run = await fixture.Campaigns.ExecuteAsync(campaign.PublicId, "WindowsService");
        var runEntity = await fixture.Db.CertificationCampaignRuns
            .Where(x => x.PublicId == run.Run.Id)
            .SingleAsync();
        var assignedSysUser = await fixture.Db.SysUsers.AsNoTracking()
            .SingleAsync(x => x.PersonId == campaign.OwnerPersonId && x.IsActive);
        var otherSysUser = await fixture.Db.SysUsers.AsNoTracking()
            .FirstAsync(x => x.Id != assignedSysUser.Id && x.IsActive && x.PersonId.HasValue);
        runEntity.RowVersion = new byte[] { 1, 2, 3 };
        await fixture.Db.SaveChangesAsync();
        JsonElement VerificationPayload()
        {
            return JsonSerializer.SerializeToElement(new
        {
            comment = "Prueba del verificador asignado",
            rowVersion = Convert.ToBase64String(runEntity.RowVersion)
        });
        }

        var unauthorizedService = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(fixture.Db), null!, null!, null!, new EffectiveAccessCalculationService(fixture.Db),
            new TestCurrentSysUserService { SysUserPublicId = otherSysUser.PublicId, Roles = new[] { SysRoleCodes.Certifier } },
            new NullAuditWriter());
        var unauthorized = await unauthorizedService.VerifyRunAsync(runEntity.PublicId, VerificationPayload(), CancellationToken.None);

        var assignedService = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(fixture.Db), null!, null!, null!, new EffectiveAccessCalculationService(fixture.Db),
            new TestCurrentSysUserService { SysUserPublicId = assignedSysUser.PublicId, Roles = new[] { SysRoleCodes.Certifier } },
            new NullAuditWriter());
        var verified = await assignedService.VerifyRunAsync(runEntity.PublicId, VerificationPayload(), CancellationToken.None);

        Assert.Equal(UseCaseHttpStatus.Forbidden, unauthorized.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, verified.Status);
        Assert.Equal(CertificationCampaignRunStatuses.Verified, runEntity.Status);
        Assert.Equal(assignedSysUser.Id, runEntity.VerifiedBySysUserId);
        Assert.Equal("Prueba del verificador asignado", runEntity.VerificationComment);
    }

    private static async Task<Guid[]> ReadManagedPublicIdsAsync(SataxisDbContext db)
    {
        var ids = new List<Guid>();

        async Task AddAsync<TEntity>(IQueryable<TEntity> query)
            where TEntity : PublicEntity
        {
            ids.AddRange(await query.AsNoTracking().Select(entity => entity.PublicId).ToArrayAsync());
        }

        await AddAsync(db.Companies);
        await AddAsync(db.OrganizationUnitTypes);
        await AddAsync(db.OrganizationUnits);
        await AddAsync(db.CostCenters);
        await AddAsync(db.Positions);
        await AddAsync(db.LaborRoles);
        await AddAsync(db.Persons);
        await AddAsync(db.OrganizationUnitPositions);
        await AddAsync(db.PersonOrganizationalAssignments);
        await AddAsync(db.PositionLaborRoles);
        await AddAsync(db.TechnicalPlatforms);
        await AddAsync(db.Connectors);
        await AddAsync(db.BusinessApplications);
        await AddAsync(db.BusinessProcesses);
        await AddAsync(db.TechnicalAccessResources);
        await AddAsync(db.TechnicalRoles);
        await AddAsync(db.TechnicalPermissions);
        await AddAsync(db.MatrixGroups);
        await AddAsync(db.SecurityMatrices);
        await AddAsync(db.SecurityMatrixVersions);
        await AddAsync(db.Accounts);
        await AddAsync(db.AccountTechnicalRoleAssignments);
        await AddAsync(db.AccountTechnicalPermissionAssignments);
        await AddAsync(db.CertificationCampaigns);
        await AddAsync(db.SysUsers.Where(user =>
            user.Username == TestDataScenarioPolicy.CampaignOwnerUsername
            || user.Username == TestDataScenarioPolicy.AreaManagerUsername));

        return ids.OrderBy(value => value).ToArray();
    }

    private static async Task AssertSeedHasNoSyntheticPhysicalObservationsAsync(TestFixture fixture)
    {
        var db = fixture.Db;
        Assert.False(await db.Accounts.AnyAsync(account => account.Source == "TestPlatformObserved"));

        var seededAccounts = await db.Accounts.AsNoTracking()
            .Where(account => account.Source == "TestData" || account.Source == "Active Directory")
            .Select(account => new { account.CreatedOnPlatformAt, account.LastLoginAt })
            .ToArrayAsync();
        Assert.NotEmpty(seededAccounts);
        Assert.All(seededAccounts, account =>
        {
            Assert.Null(account.CreatedOnPlatformAt);
            Assert.Null(account.LastLoginAt);
        });

        Assert.False(await db.AccountTechnicalRoleAssignments
            .AnyAsync(assignment => assignment.SourceSummary == "TestPlatformObserved"));
        Assert.False(await db.AccountTechnicalRoleAssignmentSources
            .AnyAsync(source => source.SourceReference == "TestPlatformObserved"));

        var directAssignments = await db.AccountTechnicalPermissionAssignments.AsNoTracking()
            .Where(assignment => assignment.SourceSummary == "DemoDirectAssignment")
            .ToArrayAsync();
        Assert.Equal(6, directAssignments.Length);
        var sqlPlatformId = await db.TechnicalPlatforms.AsNoTracking()
            .Where(platform => platform.Code == "PLAT_SQL_SERVER")
            .Select(platform => platform.Id)
            .SingleAsync();
        var directAccountIds = directAssignments.Select(assignment => assignment.AccountId).ToHashSet();
        var directAccounts = await db.Accounts.AsNoTracking()
            .Where(account => directAccountIds.Contains(account.Id))
            .ToArrayAsync();
        Assert.Equal(directAssignments.Length, directAccounts.Length);
        Assert.All(directAccounts, account => Assert.Equal(sqlPlatformId, account.TechnicalPlatformId));
        Assert.All(directAssignments, assignment =>
        {
            Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.DesiredState);
            Assert.Equal(TechnicalAccessAssignmentStates.Unknown, assignment.ObservedState);
            Assert.Null(assignment.GrantedAt);
            Assert.Null(assignment.LastObservedAt);
            Assert.Null(assignment.LastVerifiedAt);
        });
        var directIds = directAssignments.Select(assignment => assignment.Id).ToArray();
        Assert.False(await db.AccountTechnicalPermissionAssignmentSources.AnyAsync(source =>
            directIds.Contains(source.AccountTechnicalPermissionAssignmentId)
            && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation));
        Assert.Equal(directIds.Length, await db.AccountTechnicalPermissionAssignmentSources.CountAsync(source =>
            directIds.Contains(source.AccountTechnicalPermissionAssignmentId)
            && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification));
        var directSources = await db.AccountTechnicalPermissionAssignmentSources.AsNoTracking()
            .Where(source => directIds.Contains(source.AccountTechnicalPermissionAssignmentId))
            .ToListAsync();
        Assert.All(directSources, source =>
        {
            Assert.Equal("Asignación directa de prueba", source.SourceName);
            Assert.DoesNotContain("aprob", source.Reason, StringComparison.OrdinalIgnoreCase);
        });

        Assert.False(await db.AccountTechnicalConnections.AnyAsync(link =>
            link.Source == "TestData"
            && link.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution
            && (link.ObservedAccountName != null || link.ObservedStatus != null)));
    }

    private static async Task AssertEnterpriseAdScenarioAsync(TestFixture fixture)
    {
        var db = fixture.Db;
        var application = await db.BusinessApplications.AsNoTracking()
            .SingleAsync(x => x.Code == "AD_EMPRESARIAL");
        Assert.Equal("AD Empresarial", application.Name);
        Assert.False(await db.BusinessApplications.IgnoreQueryFilters()
            .AnyAsync(x => x.Code == "AD_SUCURSALES"));

        var connectorId = await db.Connectors.AsNoTracking()
            .Where(x => x.Code == "AD_NOVA")
            .Select(x => x.Id)
            .SingleAsync();
        var platformId = await db.TechnicalPlatforms.AsNoTracking()
            .Where(x => x.Code == "PLAT_WINDOWS_AD")
            .Select(x => x.Id)
            .SingleAsync();
        Assert.Equal(1, await db.BusinessApplicationConnectors.AsNoTracking()
            .CountAsync(x => x.BusinessApplicationId == application.Id && x.ConnectorId == connectorId));
        Assert.Equal(1, await db.BusinessApplicationConnectors.AsNoTracking()
            .Where(x => x.BusinessApplicationId == application.Id && x.Connector!.TechnicalConnection.TechnicalPlatformId == platformId)
            .Select(x => x.Connector!.TechnicalConnection.TechnicalPlatformId).Distinct().CountAsync());

        var enterprisePermissions = await db.TechnicalPermissions.AsNoTracking()
            .Where(x => x.BusinessApplicationId == application.Id)
            .Select(x => new
            {
                x.Code,
                x.ConnectorId,
                ResourceApplicationId = x.TechnicalAccessResource!.BusinessApplicationId,
                x.TechnicalAccessResource.ExternalReference
            })
            .ToArrayAsync();
        var expectedPermissionCodes = new[]
            {
                "GrupoGenerico1", "GrupoGenerico2", "GPR_UsuariosSucursales", "GrupoCritico",
                "Squad1_LiderTecnico", "Squad1_AnalistaFuncional"
            }
            .Concat(Enumerable.Range(1, TestDataScenarioPolicy.BranchCount)
                .Select(number => $"SUCURSAL_{number}"))
            .Select(code => "AD - " + code)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expectedPermissionCodes,
            enterprisePermissions.Select(x => x.Code).OrderBy(code => code, StringComparer.Ordinal).ToArray());
        Assert.All(enterprisePermissions, permission =>
        {
            Assert.Equal(connectorId, permission.ConnectorId);
            Assert.Null(permission.ResourceApplicationId);
            Assert.Equal(permission.Code["AD - ".Length..] + "_PR1", permission.ExternalReference);
        });

        var genericRole = await db.LaborRoles.AsNoTracking()
            .SingleAsync(x => x.Code == "RLAB_GENERICO");
        Assert.Equal("Rol Genérico", genericRole.Name);
        var genericPermissionCodes = await (
                from requirement in db.LaborRoleTechnicalPermissionRequirements.AsNoTracking()
                join permission in db.TechnicalPermissions.AsNoTracking()
                    on requirement.TechnicalPermissionId equals permission.Id
                where requirement.LaborRoleId == genericRole.Id
                select permission.Code)
            .OrderBy(code => code)
            .ToArrayAsync();
        Assert.Empty(genericPermissionCodes);
        var commonPermissionCodes = new[] { "AD - GrupoGenerico1", "AD - GrupoGenerico2" };

        var positionIds = await db.Positions.AsNoTracking()
            .Select(x => x.Id)
            .OrderBy(id => id)
            .ToArrayAsync();
        // Los once puestos SAT incorporan los permisos comunes en su rol propio.
        // Se comprueba el acceso conservado de todas las posiciones, no un único origen.
        foreach (var permissionCode in commonPermissionCodes)
        {
            var directPositions = (
                    from link in db.PositionLaborRoles.AsNoTracking()
                    join requirement in db.LaborRoleTechnicalPermissionRequirements.AsNoTracking()
                        on link.LaborRoleId equals requirement.LaborRoleId
                    where requirement.TechnicalPermission!.Code == permissionCode
                    select link.PositionId);
            var containerPositions = (
                from link in db.PositionLaborRoles.AsNoTracking()
                join requirement in db.LaborRoleTechnicalRoleRequirements.AsNoTracking() on link.LaborRoleId equals requirement.LaborRoleId
                join content in db.TechnicalRolePermissions.AsNoTracking() on requirement.TechnicalRoleId equals content.TechnicalRoleId
                where content.TechnicalPermission!.Code == permissionCode
                select link.PositionId);
            var positionsWithCommonAccess = await directPositions.Union(containerPositions)
                .Distinct().OrderBy(id => id).ToArrayAsync();
            Assert.Equal(positionIds, positionsWithCommonAccess);
        }

        var documentedEmployeeNumbers = Enumerable.Range(1, TestDataScenarioPolicy.ReusedDocumentedPersonCount)
            .Select(TestDataScenarioPolicy.EmployeeNumber)
            .ToArray();
        var documentedPersonIds = await db.Persons.AsNoTracking()
            .Where(x => documentedEmployeeNumbers.Contains(x.EmployeeNumber))
            .Select(x => x.Id)
            .OrderBy(id => id)
            .ToArrayAsync();
        var recipientPersonIds = await (
                from recipient in db.ApplicationConnectorAccountRecipients.AsNoTracking()
                join relation in db.BusinessApplicationConnectors.AsNoTracking()
                    on recipient.BusinessApplicationConnectorId equals relation.Id
                where relation.BusinessApplicationId == application.Id
                select recipient.PersonId)
            .OrderBy(id => id)
            .ToArrayAsync();
        var activeAdPersonIds = await db.AccountTechnicalConnections.AsNoTracking()
            .Where(link => link.ConnectorId == connectorId && link.Account!.PersonId.HasValue
                && link.Account.Person!.EmploymentStatus == "Active")
            .Select(link => link.Account!.PersonId!.Value)
            .Distinct()
            .OrderBy(id => id)
            .ToArrayAsync();
        // Los permisos comunes cubren todas las posiciones activas. Las Personas
        // finalizadas conservan su identidad, pero no necesitan receptores iniciales.
        Assert.Equal(activeAdPersonIds, recipientPersonIds);
        Assert.All(documentedPersonIds, id => Assert.Contains(id, recipientPersonIds));
    }

    private static async Task AssertScenarioShapeAsync(TestFixture fixture)
    {
        Assert.Equal(TestDataScenarioPolicy.GeneratedPersonCount,
            await fixture.Db.Persons.CountAsync(x => x.EmployeeNumber.StartsWith(TestDataScenarioPolicy.Prefix)));
        Assert.Equal(TestDataScenarioPolicy.GeneratedApplicationCount,
            await fixture.Db.BusinessApplications.CountAsync(x => x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "APP-")));
        Assert.Equal(TestDataScenarioPolicy.TechnicalPlatformCount,
            await fixture.Db.TechnicalPlatforms.CountAsync(x => x.Code == "PLAT_WINDOWS_AD"
                                                               || x.Code == "PLAT_SQL_SERVER"
                                                               || x.Code == "PLAT_SAP"));
        Assert.Equal(1, await fixture.Db.Connectors.CountAsync(x => x.Code == "AD_NOVA"));
        Assert.Equal(TestDataScenarioPolicy.CampaignCount,
            await fixture.Db.CertificationCampaigns.CountAsync(x => x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "CERT-")));
        Assert.Empty(await fixture.Db.CertificationCampaignRuns.ToListAsync());
        Assert.Empty(await fixture.Db.CertificationItems.ToListAsync());
        Assert.Empty(await fixture.Db.CertificationCampaignEvents.ToListAsync());
        Assert.Empty(await fixture.Db.CertificationEvidencePackages.ToListAsync());
        Assert.Empty(await fixture.Db.AccountDiscoveryExecutions.ToListAsync());
        Assert.Empty(await fixture.Db.AccessReconciliationRuns.ToListAsync());
        Assert.Empty(await fixture.Db.ConnectorRuns.ToListAsync());
        Assert.Empty(await fixture.Db.ConnectorRawSnapshots.ToListAsync());
        Assert.Empty(await fixture.Db.MatrixGroups.ToListAsync());
        Assert.Empty(await fixture.Db.SecurityMatrices.ToListAsync());
        Assert.Empty(await fixture.Db.SecurityMatrixVersions.ToListAsync());
        Assert.Empty(await fixture.Db.SecurityMatrixRows.ToListAsync());
        Assert.Empty(await fixture.Db.MatrixTemplates.ToListAsync());
        Assert.Empty(await fixture.Db.ScheduledJobs.ToListAsync());
        Assert.Empty(await fixture.Db.ScheduledJobRuns.ToListAsync());
        Assert.Empty(await fixture.Db.ExecutionQueueItems.ToListAsync());
        var businessProcessIds = await fixture.Db.BusinessProcesses.AsNoTracking()
            .Where(x => x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "BP-"))
            .Select(x => x.Id)
            .ToListAsync();
        Assert.Equal(TestDataScenarioPolicy.BusinessProcessCount, businessProcessIds.Count);
        Assert.Equal(TestDataScenarioPolicy.DocumentedApplicationBusinessProcessCount,
            await fixture.Db.BusinessApplicationBusinessProcesses.CountAsync(x => businessProcessIds.Contains(x.BusinessProcessId)));
        Assert.Equal(TestDataScenarioPolicy.DocumentedApplicationCount,
            await fixture.Db.BusinessApplicationBusinessProcesses
                .Where(x => businessProcessIds.Contains(x.BusinessProcessId))
                .Select(x => x.BusinessApplicationId)
                .Distinct()
                .CountAsync());
        if (fixture.Db.Database.IsRelational())
        {
            Assert.Equal(TestDataScenarioPolicy.AgileTribeBusinessProcessCount,
                await fixture.Db.AgileTribeBusinessProcesses.CountAsync(x => businessProcessIds.Contains(x.BusinessProcessId)));
            Assert.Equal(4,
                await fixture.Db.AgileTribeBusinessProcesses
                    .Where(x => businessProcessIds.Contains(x.BusinessProcessId))
                    .Select(x => x.AgileTribeId)
                    .Distinct()
                    .CountAsync());
        }

        Assert.Equal(2,
            await fixture.Db.OrganizationUnits.CountAsync(x => x.Code == "SUCURSAL_PR1_SUCURSAL1"
                                                           || x.Code == "SUCURSAL_PR1_SUCURSAL2"));
        Assert.Equal(TestDataScenarioPolicy.BranchCount,
            await fixture.Db.CostCenters.CountAsync(x => x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "CC-BR-")));

        var demoCompanyId = await fixture.Db.Companies
            .Where(x => x.PublicId == DefaultCompanyDefinition.PublicId)
            .Select(x => x.Id)
            .SingleAsync();
        var organizationUnitTypeCodes = await fixture.Db.OrganizationUnitTypes.AsNoTracking()
            .Where(x => x.CompanyId == demoCompanyId)
            .Select(x => x.Code)
            .OrderBy(x => x)
            .ToListAsync();
        Assert.Equal(
            new[] { "AREA", "BRANCH", "DEPARTMENT", "DIRECTION", "DIVISION", "MANAGEMENT", "SECTION", "SECTOR", "SUBMANAGEMENT", "UNIT", "ZONE" },
            organizationUnitTypeCodes);

        var checkedUnitCodes = new[]
        {
            TestDataScenarioPolicy.Prefix + "OU-TECH",
            "AREA_SUCURSALES",
            "ZONA_VILLA_MARIA",
            "SUCURSAL_PR1_SUCURSAL1",
            TestDataScenarioPolicy.Prefix + "GER-SEC",
            TestDataScenarioPolicy.Prefix + "DEPT-IAM"
        };
        var assignedUnitTypes = await (
                from unit in fixture.Db.OrganizationUnits.AsNoTracking()
                join unitType in fixture.Db.OrganizationUnitTypes.AsNoTracking()
                    on unit.OrganizationUnitTypeId equals unitType.Id
                where checkedUnitCodes.Contains(unit.Code)
                select new { unit.Code, TypeCode = unitType.Code })
            .ToDictionaryAsync(x => x.Code, x => x.TypeCode);
        Assert.Equal("DIRECTION", assignedUnitTypes[TestDataScenarioPolicy.Prefix + "OU-TECH"]);
        Assert.Equal("MANAGEMENT", assignedUnitTypes["AREA_SUCURSALES"]);
        Assert.Equal("ZONE", assignedUnitTypes["ZONA_VILLA_MARIA"]);
        Assert.Equal("BRANCH", assignedUnitTypes["SUCURSAL_PR1_SUCURSAL1"]);
        Assert.Equal("MANAGEMENT", assignedUnitTypes[TestDataScenarioPolicy.Prefix + "GER-SEC"]);
        Assert.Equal("DEPARTMENT", assignedUnitTypes[TestDataScenarioPolicy.Prefix + "DEPT-IAM"]);
        Assert.Equal(0, await fixture.Db.OrganizationUnits.CountAsync(x =>
            x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "SECTION-BR-")
            || x.Code.StartsWith(TestDataScenarioPolicy.Prefix + "UNIT-BR-")));

        var formalPositions = await fixture.Db.Positions.AsNoTracking()
            .Select(x => x.Code)
            .ToListAsync();
        Assert.Contains("POS_CAJERO", formalPositions);
        Assert.Contains("POS_GERENTE_SUCURSAL", formalPositions);
        Assert.DoesNotContain(TestDataScenarioPolicy.Prefix + "POS-BR-BACKOFFICE", formalPositions);
        Assert.False(await fixture.Db.Positions.IgnoreQueryFilters()
            .AnyAsync(x => x.Code == TestDataScenarioPolicy.Prefix + "POS-BR-BACKOFFICE"));
        Assert.False(await fixture.Db.LaborRoles.IgnoreQueryFilters()
            .AnyAsync(x => x.Code == TestDataScenarioPolicy.Prefix + "LR-BR-BACKOFFICE"));
        var removedEmployeeNumbers = new[] { 52, 64, 76, 88, 100, 184 }
            .Select(TestDataScenarioPolicy.EmployeeNumber).ToArray();
        Assert.False(await fixture.Db.Persons.IgnoreQueryFilters()
            .AnyAsync(x => removedEmployeeNumbers.Contains(x.EmployeeNumber)));
        var removedAccountNames = new[]
        {
            "jnavarro02", "dbenitez", "imendez", "vpereyra", "gtorres", "dlopez",
            "jnavarro02sql", "dbenitezsql", "imendezsql", "vpereyrasql", "gtorressql", "dlopezsql"
        };
        Assert.False(await fixture.Db.Accounts.IgnoreQueryFilters()
            .AnyAsync(x => removedAccountNames.Contains(x.Username)));
        Assert.Contains(TestDataScenarioPolicy.Prefix + "POS-OPS-MGR", formalPositions);

        Assert.Equal(TestDataScenarioPolicy.GeneratedPersonCount,
            await fixture.Db.PersonOrganizationalAssignments.CountAsync(x => x.AssignmentSource == "TestData"));
        Assert.Equal(1,
            await fixture.Db.PersonAdditionalLaborRoleAssignments.CountAsync(x => x.AssignmentSource == "TestData"));
        Assert.Equal(TestDataScenarioPolicy.BranchEmployeeCount,
            await fixture.Db.Persons.CountAsync(x => x.EmployeeNumber.CompareTo(TestDataScenarioPolicy.EmployeeNumber(41)) >= 0
                                                   && x.EmployeeNumber.CompareTo(TestDataScenarioPolicy.EmployeeNumber(172)) <= 0));

        var adPlatformId = await fixture.Db.TechnicalPlatforms.AsNoTracking()
            .Where(x => x.Code == "PLAT_WINDOWS_AD")
            .Select(x => x.Id)
            .SingleAsync();
        var demoAccountNames = await fixture.Db.Accounts.AsNoTracking()
            .Where(x => x.Source == "TestData" && x.PersonId.HasValue && x.TechnicalPlatformId == adPlatformId)
            .Select(x => x.Username)
            .Take(1000)
            .ToListAsync();
        Assert.NotEmpty(demoAccountNames);
        Assert.DoesNotContain(demoAccountNames, username => username.Contains(".", StringComparison.Ordinal));
        Assert.DoesNotContain(demoAccountNames, username => username.EndsWith("sql", StringComparison.Ordinal));
        Assert.DoesNotContain(demoAccountNames, username => username.EndsWith("sap", StringComparison.Ordinal));
        Assert.DoesNotContain(demoAccountNames, username => username.EndsWith("crm", StringComparison.Ordinal));

        var documentedAdAccountNames = await fixture.Db.Accounts.AsNoTracking()
            .Where(x => x.Source == "Active Directory" && x.PersonId.HasValue)
            .Select(x => x.Username)
            .ToListAsync();
        Assert.Contains("macosta_pr1", documentedAdAccountNames);
        Assert.Contains("jgarcia_pr1", documentedAdAccountNames);
        Assert.DoesNotContain(documentedAdAccountNames, username => username.EndsWith("sql", StringComparison.Ordinal));

        var personAccountCount = await fixture.Db.Accounts.CountAsync(x => x.PersonId.HasValue);
        Assert.True(personAccountCount >= TestDataScenarioPolicy.MinimumAccountCount,
            $"Se esperaban al menos {TestDataScenarioPolicy.MinimumAccountCount} cuentas de Personas y se obtuvieron {personAccountCount}.");
        Assert.Empty(await fixture.Db.DetectedTechnicalAccesses.ToListAsync());
        Assert.True(await fixture.Db.OrganizationUnitPositions.CountAsync() >= 7);
        Assert.True(await fixture.Db.OrganizationUnitPositionLaborRoles.CountAsync() >= 6);
        Assert.True(await fixture.Db.LaborRoleTechnicalRoleRequirements.CountAsync() > 0);
        Assert.True(await fixture.Db.LaborRoleTechnicalPermissionRequirements.CountAsync() > 0);
        var rolePermissionCount = await fixture.Db.TechnicalRolePermissions.CountAsync();
        Assert.True(rolePermissionCount > 0);
        var permissionIds = await fixture.Db.TechnicalPermissions.Select(x => x.Id).ToListAsync();
        var sapPermissionCount = await fixture.Db.TechnicalPermissions.CountAsync(x => x.Action == "SapRoleProfile");
        Assert.Equal(4, sapPermissionCount);
        Assert.Equal((permissionIds.Count - sapPermissionCount) * 5 + sapPermissionCount * 4,
            await fixture.Db.TechnicalPermissionOperations.CountAsync(x => permissionIds.Contains(x.TechnicalPermissionId)));
        var implementationTypes = await fixture.Db.TechnicalPermissions.AsNoTracking()
            .Select(x => x.Action)
            .Distinct()
            .ToListAsync();
        Assert.Equal(
            new[] { "AdGroupMembership", "SapRoleProfile", "SqlEntitlementTable" },
            implementationTypes.OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain("SqlDatabaseRole", implementationTypes);
        Assert.DoesNotContain("SqlObjectGrant", implementationTypes);
        Assert.DoesNotContain("SqlCustomCommand", implementationTypes);
        Assert.Contains("SapRoleProfile", implementationTypes);
        Assert.DoesNotContain("PermissionSetAssignment", implementationTypes);
        var sqlPermissionOperations = await (
            from permission in fixture.Db.TechnicalPermissions.AsNoTracking()
            join operation in fixture.Db.TechnicalPermissionOperations.AsNoTracking() on permission.Id equals operation.TechnicalPermissionId
            where permission.Action == "SqlEntitlementTable"
            select new { permission.Code, permission.Action, permission.ConnectorId, operation.OperationType, operation.ExecutionMode, operation.CommandTemplate })
            .ToListAsync();
        Assert.All(sqlPermissionOperations, operation => Assert.Equal(
            operation.Code == "SATCS_USUARIO_NORMAL" && operation.OperationType == "Revoke"
                ? TechnicalPermissionExecutionModes.Automatic
                : TechnicalPermissionExecutionModes.InheritConnector,
            operation.ExecutionMode));
        Assert.All(sqlPermissionOperations, operation => Assert.Null(operation.CommandTemplate));
        Assert.All(sqlPermissionOperations, operation => Assert.Equal("SqlEntitlementTable", operation.Action));
        var sqlConnectorIds = sqlPermissionOperations.Select(operation => operation.ConnectorId).Distinct().ToList();
        var sqlConnectors = await fixture.Db.Connectors.AsNoTracking().Where(x => sqlConnectorIds.Contains(x.Id)).ToListAsync();
        var sqlMechanisms = sqlConnectors.SelectMany(ConnectorAccessMechanisms.Read).ToArray();
        Assert.All(sqlMechanisms, mechanism => Assert.Equal("SqlEntitlementTable", mechanism.Kind));
        var commercialMechanism = Assert.Single(sqlMechanisms.Where(mechanism => mechanism.Name == "Autorizaciones de Gestión Comercial"));
        Assert.Empty(commercialMechanism.StatusColumn);
        Assert.Empty(commercialMechanism.ActiveValue);
        Assert.Empty(commercialMechanism.RevokedValue);
        Assert.All(await fixture.Db.TechnicalPermissions.Where(x => sqlConnectorIds.Contains(x.ConnectorId)).ToListAsync(),
            permission => Assert.Contains(sqlMechanisms, mechanism => mechanism.Id == permission.AccessMechanismId));
        var sqlCommands = sqlMechanisms.SelectMany(x => x.Operations).ToArray();
        Assert.Contains(sqlCommands, command => command.OperationType == TechnicalPermissionOperationTypes.Grant && command.CommandTemplate?.Contains("MERGE seguridad.AccesosUsuarios WITH (HOLDLOCK)", StringComparison.OrdinalIgnoreCase) == true);
        Assert.All(sqlCommands, command => Assert.DoesNotContain("EmployeeNumber", command.CommandTemplate ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(sqlCommands, command => command.OperationType == TechnicalPermissionOperationTypes.Revoke && command.CommandTemplate?.Contains("UPDATE seguridad.AccesosUsuarios", StringComparison.OrdinalIgnoreCase) == true);
        Assert.All(sqlCommands, command => Assert.DoesNotContain("EXEC seguridad.", command.CommandTemplate ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(sqlCommands, command => command.OperationType == TechnicalPermissionOperationTypes.Verify && command.CommandTemplate?.Contains("SELECT CAST(CASE WHEN EXISTS", StringComparison.OrdinalIgnoreCase) == true);
        Assert.Contains(sqlCommands, command => command.OperationType == TechnicalPermissionOperationTypes.Rollback && command.ExecutionMode == "Unavailable");
        Assert.All(sqlCommands, command => Assert.DoesNotContain("SataxisCommercialApplicationPermissions", command.CommandTemplate ?? string.Empty, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(fixture.Agile.Commands, command => command.Command == AgileCommand.UpsertTribe);
        Assert.All(fixture.Agile.Commands.Where(command => command.Command is AgileCommand.UpsertTribe or AgileCommand.UpsertSquad),
            command => Assert.Null(command.Parameters["@startDate"]));
        Assert.Contains(fixture.Agile.Commands, command => command.Command == AgileCommand.UpsertStructureRoleConfiguration);
    }

    private static async Task AssertDeterministicDynamicQueryFixturesAsync(TestFixture fixture)
    {
        Assert.Equal(
            TestDataPublicIds.For<AccessGovernancePolicy>("SATAXIS-TEST-ACCESS-GOVERNANCE"),
            await fixture.Db.Set<AccessGovernancePolicy>()
                .Where(x => x.Code == "SATAXIS-TEST-ACCESS-GOVERNANCE")
                .Select(x => x.PublicId)
                .SingleAsync());
        Assert.Equal(
            TestDataPublicIds.For<ActionGovernancePolicy>("SATAXIS-TEST-ACTION-GOVERNANCE"),
            await fixture.Db.Set<ActionGovernancePolicy>()
                .Where(x => x.Code == "SATAXIS-TEST-ACTION-GOVERNANCE")
                .Select(x => x.PublicId)
                .SingleAsync());
        Assert.Empty(await fixture.Db.Set<MatrixTemplate>().ToListAsync());
        var additionalLaborRoleAssignment = await fixture.Db.Set<PersonAdditionalLaborRoleAssignment>()
            .Where(x => x.Person!.EmployeeNumber == "SATAXIS-TEST-0001" && x.LaborRole!.Code == "RLAB_CAJERO")
            .SingleAsync();
        Assert.Equal(
            TestDataPublicIds.For<PersonAdditionalLaborRoleAssignment>("SATAXIS-TEST-0001", "RLAB_CAJERO"),
            additionalLaborRoleAssignment.PublicId);
        Assert.Equal("Inactive", additionalLaborRoleAssignment.Status);
        Assert.Null(additionalLaborRoleAssignment.ValidTo);
        Assert.Equal(
            TestDataPublicIds.For<ReportDefinition>("SATAXIS-TEST-REPORT"),
            await fixture.Db.Set<ReportDefinition>()
                .Where(x => x.Code == "SATAXIS-TEST-REPORT")
                .Select(x => x.PublicId)
                .SingleAsync());
        Assert.Empty(await fixture.Db.Set<ScheduledJob>().ToListAsync());
        Assert.Equal(
            TestDataPublicIds.For<SoDRule>("SATAXIS-TEST-SOD-RULE"),
            await fixture.Db.Set<SoDRule>()
                .Where(x => x.Code == "SATAXIS-TEST-SOD-RULE")
                .Select(x => x.PublicId)
                .SingleAsync());
    }

    private static SystemParameter Parameter(
        string key,
        string value
    )
    {
        return new()
        {
            Key = key,
            Value = value,
            ValueType = "String",
            Group = "TestData",
            Description = "Parámetro de prueba de integración.",
            IsEditable = false
        };
    }

    private sealed record ScenarioCounts(
        int People,
        int Applications,
        int BusinessProcesses,
        int ApplicationBusinessProcessLinks,
        int TribeBusinessProcessLinks,
        int Accounts,
        int Campaigns,
        int ConnectorRuns,
        int QueueItems
    )
    {
        public static async Task<ScenarioCounts> ReadAsync(SataxisDbContext db)
        {
            return new(
                await db.Persons.IgnoreQueryFilters().CountAsync(),
                await db.BusinessApplications.IgnoreQueryFilters().CountAsync(),
                await db.BusinessProcesses.IgnoreQueryFilters().CountAsync(),
                await db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().CountAsync(),
                await db.AgileTribeBusinessProcesses.IgnoreQueryFilters().CountAsync(),
                await db.Accounts.IgnoreQueryFilters().CountAsync(),
                await db.CertificationCampaigns.IgnoreQueryFilters().CountAsync(),
                await db.ConnectorRuns.IgnoreQueryFilters().CountAsync(),
                await db.ExecutionQueueItems.IgnoreQueryFilters().CountAsync());
        }
    }

    private sealed class EmptyAccessImpactPopulationQuery : IAccessImpactPopulationQuery
    {
        public Task<AccessEntityImpactPopulation?> GetForBusinessApplicationByInternalIdAsync(
            long internalBusinessApplicationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<IReadOnlyList<long>> GetForTechnicalPermissionCompositionByInternalIdsAsync(
            long internalTechnicalPermissionId, IReadOnlyCollection<long> internalTechnicalRoleIds,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<long>>([]);

        public Task<AccessEntityImpactPopulation?> GetForOrganizationUnitByInternalIdAsync(
            long internalOrganizationUnitId, CancellationToken cancellationToken = default) =>
            Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<PositionImpactPopulation?> GetForPositionChangeByInternalIdAsync(
            long internalPositionId, CancellationToken cancellationToken = default) =>
            GetForPositionByInternalIdAsync(internalPositionId, cancellationToken);

        public Task<AccessEntityImpactPopulation?> GetForOrganizationUnitPositionByInternalIdAsync(
            long internalOrganizationUnitPositionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<PositionImpactPopulation?> GetForPositionByInternalIdAsync(
            long internalPositionId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<PositionImpactPopulation?>(null);
        }

        public Task<RoleImpactPopulation?> GetForTechnicalRoleByInternalIdAsync(
            long internalTechnicalRoleId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<RoleImpactPopulation?>(null);
        }

        public Task<AccessEntityImpactPopulation?> GetForLaborRoleByInternalIdAsync(
            long internalLaborRoleId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<AccessEntityImpactPopulation?>(null);
        }

        public Task<AccessEntityImpactPopulation?> GetForTechnicalPermissionByInternalIdAsync(
            long internalTechnicalPermissionId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<AccessEntityImpactPopulation?>(null);
        }

        public Task<AccessEntityImpactPopulation?> GetForAgileRoleByInternalIdAsync(
            long internalAgileRoleId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<AccessEntityImpactPopulation?>(null);
        }

        public Task<AccessEntityImpactPopulation?> GetForAgileStructureByInternalIdAsync(
            string structureType,
            long internalStructureId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<AccessEntityImpactPopulation?>(null);
        }
    }

    private static async Task<(
        Person Person,
        ApplicationConnectorAccountRecipientAccessService Service,
        ApplicationConnectorAccountRecipientAccessWorkspace Workspace,
        Guid FirstConnectorId,
        Guid SecondConnectorId)> PrepareAccountReplicationScenarioAsync(
        TestFixture fixture,
        bool allowReuse)
    {
        var account = await fixture.Db.Accounts
            .SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var person = await fixture.Db.Persons.SingleAsync(x => x.Id == account.PersonId);
        var currentLinks = await fixture.Db.ApplicationConnectorAccountRecipients
            .Where(x => x.PersonId == person.Id && !x.IsDeleted)
            .ToArrayAsync();
        foreach (var link in currentLinks)
        {
            link.Status = "Inactive";
            link.IsDeleted = true;
            link.DeletedAt = DateTimeOffset.UtcNow;
        }

        await ConfigureImmediateAccountCreationAsync(fixture.Db);
        var reuseParameters = await fixture.Db.SystemParameters.IgnoreQueryFilters()
            .Where(x => x.Key == AccountCreationParameters.AllowAccountReuseOnReplication)
            .ToArrayAsync();
        fixture.Db.SystemParameters.RemoveRange(reuseParameters);
        fixture.Db.SystemParameters.Add(new SystemParameter
        {
            Key = AccountCreationParameters.AllowAccountReuseOnReplication,
            Value = allowReuse ? "true" : "false",
            ValueType = "Boolean",
            Group = "Governance",
            Description = "Configuración de prueba para la réplica de Cuentas",
            IsSensitive = false,
            IsEditable = true
        });
        await fixture.Db.SaveChangesAsync();

        var service = new ApplicationConnectorAccountRecipientAccessService(
            fixture.Db,
            new EffectiveAccessCalculationService(fixture.Db),
            new AccessGovernancePolicyService(fixture.Db),
            new NullAuditWriter(),
            modelTasks: new AccessChangeTaskApplicationService(fixture.Db, new TestCurrentSysUserService()));
        var initialWorkspaceResponse = await service.GetAsync(person.PublicId);
        var initialWorkspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>(initialWorkspaceResponse.Value);
        var firstExpectedTarget = initialWorkspace.ExpectedAccess.First();
        var firstConnector = await fixture.Db.Connectors
            .SingleAsync(x => x.PublicId == firstExpectedTarget.ConnectorId);
        var application = await fixture.Db.BusinessApplications
            .SingleAsync(x => x.PublicId == firstExpectedTarget.BusinessApplicationId);
        var laborRole = await fixture.Db.LaborRoles
            .FirstAsync(x => !x.IsDeleted && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"));
        var suffix = Guid.NewGuid().ToString("N");
        var secondConnector = new Connector
        {
            PublicId = Guid.NewGuid(),
            Code = $"CONN-REPLICA-{suffix}",
            Name = "Conector secundario para prueba de réplica",
            TechnicalConnectionId = firstConnector.TechnicalConnectionId,
            Status = "Active"
        };
        var additionalLaborRole = new PersonAdditionalLaborRoleAssignment
        {
            PublicId = Guid.NewGuid(),
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            AssignmentSource = "Test",
            AssignmentReason = "Habilitar un segundo Conector esperado en la prueba de réplica",
            Status = "Active"
        };
        fixture.Db.AddRange(secondConnector, additionalLaborRole);
        await fixture.Db.SaveChangesAsync();

        var technicalRole = new TechnicalRole
        {
            PublicId = Guid.NewGuid(),
            Code = $"ROL-REPLICA-{suffix}",
            Name = "Rol técnico para prueba de réplica",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
            BusinessApplicationId = application.Id,
            ConnectorId = secondConnector.Id,
            Status = "Active"
        };
        fixture.Db.AddRange(
            new BusinessApplicationConnector
            {
                BusinessApplicationId = application.Id,
                ConnectorId = secondConnector.Id,
            },
            technicalRole);
        await fixture.Db.SaveChangesAsync();
        fixture.Db.LaborRoleTechnicalRoleRequirements.Add(new LaborRoleTechnicalRoleRequirement
        {
            LaborRoleId = laborRole.Id,
            TechnicalRoleId = technicalRole.Id
        });
        await fixture.Db.SaveChangesAsync();

        var workspaceResponse = await service.GetAsync(person.PublicId);
        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>(workspaceResponse.Value);
        var expectedConnectorIds = workspace.ExpectedAccess.Select(x => x.ConnectorId).Distinct().ToArray();
        Assert.Contains(firstConnector.PublicId, expectedConnectorIds);
        Assert.Contains(secondConnector.PublicId, expectedConnectorIds);

        return (person, service, workspace, firstConnector.PublicId, secondConnector.PublicId);
    }

    private sealed class TestFixture : IAsyncDisposable
    {
        private static readonly InMemoryDatabaseRoot DatabaseRoot = new();

        private TestFixture(
            SataxisDbContext db,
            DemoDataService testData,
            CertificationCampaignApplicationService campaigns,
            ConnectorCaptureService capture,
            RecordingAgileGovernanceStore agile
        )
        {
            Db = db;
            TestData = testData;
            Campaigns = campaigns;
            Capture = capture;
            Agile = agile;
        }

        public SataxisDbContext Db { get; }
        public DemoDataService TestData { get; }
        public CertificationCampaignApplicationService Campaigns { get; }
        public ConnectorCaptureService Capture { get; }
        public RecordingAgileGovernanceStore Agile { get; }

        public static async Task<TestFixture> CreateAsync(ICertificationScopeResolver? scopeResolver = null,
            string? directoryProfilePath = null, string? sqlProfilePath = null,
            DbContextOptions<SataxisDbContext>? databaseOptions = null,
            bool useRealScopeResolver = false, string? satControlStageProfilePath = null,
            string? softwareSecurityProfilePath = null, bool includeDemo = false, string? sapProfilePath = null,
            bool includePr2 = false)
        {
            // La raíz compartida permite que EF reutilice su proveedor interno. El
            // nombre único mantiene aislada cada prueba y Dispose elimina su store.
            var options = databaseOptions ?? new DbContextOptionsBuilder<SataxisDbContext>()
                .UseInMemoryDatabase("test-data-" + Guid.NewGuid().ToString("N"), DatabaseRoot)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var db = new SataxisDbContext(options);
            if (db.Database.IsRelational())
            {
                ValidateSqlTestDatabase(db);
                await db.Database.MigrateAsync();
            }
            else
                await db.Database.EnsureCreatedAsync();

            if (!db.Database.IsRelational())
            {
                db.Companies.Add(new Company
                {
                    PublicId = DefaultCompanyDefinition.PublicId,
                    Code = DefaultCompanyDefinition.Code,
                    Name = DefaultCompanyDefinition.Name,
                    LegalName = DefaultCompanyDefinition.LegalName,
                    TaxId = DefaultCompanyDefinition.TaxId,
                    Description = DefaultCompanyDefinition.Description
                });
                await db.SaveChangesAsync();
            }

            db.SystemParameters.Add(new SystemParameter
            {
                Key = SystemTimeZoneParameter.Key,
                Value = TimeZoneInfo.Utc.Id,
                ValueType = "String",
                Group = "General"
            });
            await db.SaveChangesAsync();

            var passwordHasher = new Pbkdf2PasswordHasher();
            var roleDefinitions = new (string Code, string Name)[]
            {
                (SysRoleCodes.SuperAdministrator, "Superadministrador"),
                (SysRoleCodes.IamAdministrator, "Administrador IAM / Seguridad"),
                (SysRoleCodes.ApplicationOwner, "Responsable de aplicación"),
                (SysRoleCodes.AreaManager, "Responsable de Área"),
                (SysRoleCodes.Certifier, "Certificador"),
                (SysRoleCodes.Remediator, "Remediador"),
                (SysRoleCodes.Auditor, "Auditor"),
                (SysRoleCodes.ConnectorOperator, "Operador de Conectores"),
                (SysRoleCodes.ReadOnlyUser, "Usuario de consulta")
            };
            var roles = roleDefinitions.Select(definition => new SysRole
            {
                Code = definition.Code,
                Name = definition.Name,
                IsSystemRole = true,
                IsActive = true
            }).ToArray();
            foreach (var role in roles) db.AddInitialRoleGrants(role);
            db.SysRoles.AddRange(roles);
            await db.SaveChangesAsync();
            var superAdministratorRole = roles.Single(x => x.Code == SysRoleCodes.SuperAdministrator);
            var admin = new SysUser
            {
                Username = "admin",
                Email = "admin@example.invalid",
                DisplayName = "Administrador",
                PasswordHash = passwordHasher.HashPassword("AdminTest123!"),
                PasswordMetadata = "PBKDF2-SHA256",
                IsActive = true
            };
            db.SysUsers.Add(admin);
            await db.SaveChangesAsync();
            db.SysUserRoles.Add(new SysUserRole
            {
                SysUserId = admin.Id,
                SysRoleId = superAdministratorRole.Id
            });
            await db.SaveChangesAsync();

            var audit = new NullAuditWriter();
            var capture = new ConnectorCaptureService(
                db,
                new RejectingExternalSqlReadService(),
                new PassThroughSecretProtector(),
                audit,
                NullLogger<ConnectorCaptureService>.Instance);
            var queue = new ExecutionQueueService(db);
            var agile = new RecordingAgileGovernanceStore();
            var testConfiguration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["SATAxis:ConfigurationSecretKey"] = "clave-exclusiva-de-pruebas-no-productiva",
                    ["TestData:DirectoryConnectionProfilePath"] = directoryProfilePath ?? string.Empty,
                    ["TestData:SqlConnectionProfilePath"] = sqlProfilePath ?? string.Empty,
                    ["TestData:SatControlStageConnectionProfilePath"] = satControlStageProfilePath ?? string.Empty,
                    ["TestData:SoftwareSecurityConnectionProfilePath"] = softwareSecurityProfilePath ?? string.Empty,
                    ["TestData:SapConnectionProfilePath"] = sapProfilePath ?? string.Empty,
                    ["TestData:Demo:DirectoryConnectionProfilePath"] = string.Empty,
                    ["TestData:Demo:SqlConnectionProfilePath"] = string.Empty,
                    ["TestData:Demo:SatControlStageConnectionProfilePath"] = string.Empty,
                    ["TestData:Demo:SoftwareSecurityConnectionProfilePath"] = string.Empty,
                    ["TestData:PR2:DirectoryConnectionProfilePath"] = string.Empty,
                    ["TestData:PR2:SqlConnectionProfilePath"] = string.Empty,
                    ["TestData:PR2:SatControlStageConnectionProfilePath"] = string.Empty,
                    ["TestData:PR2:SoftwareSecurityConnectionProfilePath"] = string.Empty
                }).Build();
            IAgileGovernanceStore agileStore = db.Database.IsRelational() ? new AgileGovernanceStore(db) : agile;
            var defaultSet = new DefaultTestDataSet(db, audit, agileStore, passwordHasher,
                new ConfigurationSecretProtector(testConfiguration), testConfiguration);
            var sets = new List<ITestDataSet> { defaultSet };
            if (includeDemo)
                sets.Add(new SATAxis.Infrastructure.TestData.Sets.Demo.DemoTestDataSet(db, audit, agileStore,
                    passwordHasher, new ConfigurationSecretProtector(testConfiguration), testConfiguration));
            if (includePr2)
                sets.Add(new SATAxis.Infrastructure.TestData.Sets.Pr2.Pr2TestDataSet(db, audit, agileStore,
                    passwordHasher, new ConfigurationSecretProtector(testConfiguration), testConfiguration));
            var testData = new DemoDataService(db, queue, sets);
            var effectiveScopeResolver = scopeResolver;
            if (effectiveScopeResolver is null && useRealScopeResolver)
            {
                effectiveScopeResolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
            }
            var campaigns = new CertificationCampaignApplicationService(
                db,
                new CertificationEvaluationEngine(),
                audit,
                capture,
                new AccessRemediationTaskService(db, audit, new RejectingAccessImpactService(), new TestCurrentSysUserService()),
                new TestCurrentSysUserService(),
                scopeResolver: effectiveScopeResolver);

            return new TestFixture(db, testData, campaigns, capture, agile);
        }

        public async ValueTask DisposeAsync()
        {
            Db.ChangeTracker.Clear();
            if (Db.Database.IsRelational())
                ValidateSqlTestDatabase(Db);
            await Db.Database.EnsureDeletedAsync();
            await Db.DisposeAsync();
        }

        private static void ValidateSqlTestDatabase(SataxisDbContext db)
        {
            const string prefix = "SATAxisDemoOriginTest_";
            var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(db.Database.GetConnectionString());
            if (!string.Equals(connection.DataSource, "localhost", StringComparison.OrdinalIgnoreCase)
                || !connection.InitialCatalog.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(connection.InitialCatalog[prefix.Length..], "N", out _))
                throw new InvalidOperationException("El fixture sólo puede crear o eliminar su base SQL local temporal identificada.");
        }
    }

    private sealed class ThrowingCertificationScopeResolver(string message) : ICertificationScopeResolver
    {
        public Task<PagedResult<EnterpriseLookupItem>> SearchOptionsAsync(
            CertificationScopeOptionsRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<EnterpriseLookupItem>> GetOptionsByIdsAsync(
            string type,
            IReadOnlyList<Guid>? ids,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<CertificationResolvedScope> ResolveAsync(
            IReadOnlyList<CertificationScopeDimension>? dimensions,
            CancellationToken cancellationToken = default
        )
        {
            throw new InvalidOperationException(message);
        }

        public Task<CertificationResolvedDefinitionScope> ResolveDefinitionAsync(
            CertificationScopeDefinition definition,
            CancellationToken cancellationToken = default
        )
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }

    private sealed class PassThroughSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value)
        {
            return false;
        }
        public string Protect(string? plainText)
        {
            return plainText ?? string.Empty;
        }
        public string Unprotect(string? protectedOrPlainText)
        {
            return protectedOrPlainText ?? string.Empty;
        }
    }

    private sealed class RejectingExternalSqlReadService : IExternalSqlReadService
    {
        public Task<ExternalSqlPreviewResult> PreviewAsync(
            IReadOnlyDictionary<string, object?> configuration,
            CancellationToken cancellationToken = default
        )
        {
            throw new InvalidOperationException("El escenario de prueba no debe usar una plataforma SQL externa.");
        }

        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(
            string configurationJson,
            CancellationToken cancellationToken = default
        )
        {
            throw new InvalidOperationException("El escenario de prueba no debe usar una plataforma SQL externa.");
        }

        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(
            string configurationJson,
            IReadOnlyCollection<string> externalAccountIds,
            CancellationToken cancellationToken = default
        )
        {
            throw new InvalidOperationException("El escenario de prueba no debe usar una plataforma SQL externa.");
        }

    }

    private static async Task<CertificationCampaign> CreateCertificationCampaignForTestAsync(
        TestFixture fixture,
        string applicationCode = "CORE",
        long? ownerPersonId = null)
    {
        var application = await fixture.Db.BusinessApplications.SingleAsync(
            x => x.Code == TestDataScenarioPolicy.Prefix + "APP-" + applicationCode);
        var ownerId = ownerPersonId ?? application.FunctionalOwnerPersonId
            ?? throw new InvalidOperationException("La Aplicación de prueba no tiene responsable.");
        var companyId = await fixture.Db.Persons.Where(x => x.Id == ownerId)
            .Select(x => x.CompanyId).SingleAsync();
        var personIds = await fixture.Db.Persons
            .Where(x => x.EmployeeNumber.StartsWith(TestDataScenarioPolicy.Prefix))
            .OrderBy(x => x.EmployeeNumber)
            .Skip(TestDataScenarioPolicy.ReusedDocumentedPersonCount)
            .Take(5)
            .Select(x => x.PublicId)
            .ToArrayAsync();
        var campaign = new CertificationCampaign
        {
            PublicId = Guid.NewGuid(),
            Code = TestDataScenarioPolicy.Prefix + "CERT-APP-" + applicationCode,
            Name = "Certificación de prueba · " + application.Name,
            Type = "ByApplication",
            ScopeJson = JsonSerializer.Serialize(new
            {
                personIds,
                businessApplicationIds = new[] { application.PublicId },
                scopeType = "Application",
                scopeName = application.Name,
                includeCompliant = true,
                includeMissing = true,
                includeExcess = true,
                includeOrphans = true,
                includeInactive = true,
                executionMode = "Manual",
                evidenceMode = "FreshConnectorCapture"
            }),
            // Estos casos operativos parten de una Campaña con activación efectiva.
            Status = CertificationCampaignStatuses.Scheduled,
            Schedule = "Manual",
            CompanyId = companyId,
            OwnerPersonId = ownerId,
            LastExecutionStatus = "NotStarted",
            EvaluationVersion = CertificationEvaluationVersions.Current
        };
        fixture.Db.CertificationCampaigns.Add(campaign);
        await fixture.Db.SaveChangesAsync();

        // Estas capturas pertenecen al caso de prueba, no a la carga demo.
        var testConnectors = await fixture.Db.Connectors
            .Include(x => x.TechnicalConnection)
            .Where(x => x.TechnicalConnection.Type == TechnicalConnectionTypes.TestData)
            .ToListAsync();
        foreach (var connector in testConnectors)
        {
            if (!await fixture.Db.ConnectorRuns.AnyAsync(x => x.ConnectorId == connector.Id))
                await fixture.Capture.CaptureAsync(connector.PublicId, new RunConnectorRequest(false, "Prueba de certificación"));
        }
        return campaign;
    }

    private static async Task EnsureActiveSysUsersForCampaignOwnersAsync(SataxisDbContext db)
    {
        var ownerPersonIds = await db.CertificationCampaigns.AsNoTracking()
            .Where(campaign => campaign.OwnerPersonId.HasValue)
            .Select(campaign => campaign.OwnerPersonId!.Value)
            .Distinct()
            .ToListAsync();
        var existingUsers = await db.SysUsers
            .Where(sysUser => sysUser.PersonId.HasValue && ownerPersonIds.Contains(sysUser.PersonId.Value))
            .ToDictionaryAsync(sysUser => sysUser.PersonId!.Value);

        foreach (var ownerPersonId in ownerPersonIds)
        {
            if (existingUsers.TryGetValue(ownerPersonId, out var existingUser))
            {
                existingUser.IsActive = true;
                continue;
            }

            db.SysUsers.Add(new SysUser
            {
                PublicId = Guid.NewGuid(),
                Username = $"test-certifier-{ownerPersonId}",
                Email = $"test-certifier-{ownerPersonId}@sataxis.test",
                DisplayName = $"Certificador de prueba {ownerPersonId}",
                PersonId = ownerPersonId,
                IsActive = true
            });
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; init; }
        public long? SysUserId { get; init; }
        public string Username => "sataxis-integration-test";
        public IReadOnlyList<string> Roles { get; init; } = new[] { SysRoleCodes.SuperAdministrator };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "SATAxisIntegrationTest";
        public string CorrelationId => "sataxis-test";
        public string RequestPath => "/worker/certification";
        public string HttpMethod => "BATCH";
    }

    private sealed class RejectingAccessImpactService : IAccessImpactService
    {
        public Task BeginTemporalReconciliationNoticeByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        private static Task<T> Reject<T>()
        {
            return Task.FromException<T>(new InvalidOperationException("La evaluación no debe ejecutar cambios de acceso."));
        }

        public Task ApplyAdditionalLaborRoleDefinitionByInternalTaskIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
            => Reject<object?>();

        public Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>?> PreviewLaborRoleAccountsAsync(
            Guid personId, Guid laborRoleId, CancellationToken cancellationToken = default)
            => Reject<IReadOnlyList<LogicalAccountRequirementPreviewDto>?>();

        public Task<AccessImpactResultDto?> AssignLaborRoleAsync(
            Guid personId,
            Guid laborRoleId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task<AccessImpactResultDto?> AssignLaborRoleByInternalIdAsync(
            long personId,
            long laborRoleId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task<AccessImpactResultDto?> RemoveLaborRoleAssignmentAsync(
            Guid personId,
            Guid assignmentId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task<AccessImpactResultDto?> RemoveLaborRoleAssignmentByInternalIdAsync(
            long personId,
            long assignmentId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task<AccessImpactResultDto?> ApplyPositionModelAsync(
            Guid personId,
            Guid? positionId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task<AccessImpactResultDto?> ApplyPositionModelByInternalIdAsync(
            long personId,
            long? positionId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task<AccessImpactResultDto?> ReconcilePersonAccessByInternalIdAsync(
            long personId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task ApplyLaborRoleModelChangeByInternalIdAsync(
            long laborRoleId,
            string afterJson,
            long? executionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<object?>();
        }
        public Task PrepareAgileActivationCheckpointByInternalIdAsync(
            string entityType,
            long internalEntityId,
            string afterJson,
            long internalExecutionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<object?>();
        }
        public Task<IReadOnlyList<long>> ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
            long agileStructureRoleConfigurationId,
            string afterJson,
            long? executionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<IReadOnlyList<long>>();
        }
        public Task ApplyAgileRoleChangeByInternalIdAsync(
            long agileRoleId,
            string afterJson,
            long? executionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<object?>();
        }
        public Task ApplyAgileStructureChangeByInternalIdAsync(
            string structureType,
            long structureId,
            string afterJson,
            long? executionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<object?>();
        }
        public Task ApplyPersonAgileLifecycleByInternalIdAsync(
            long personId,
            string action,
            long? executionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<object?>();
        }
        public Task<AccessImpactResultDto?> ApplyPersonAgileRoleAssignmentByInternalIdAsync(
            long assignmentId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task<AccessImpactResultDto?> RemovePersonAgileRoleAssignmentByInternalIdAsync(
            long assignmentId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AccessImpactResultDto?>();
        }
        public Task<AutomatedRemediationResultDto?> ExecuteAccessRemediationTaskByInternalIdAsync(
            long accessRemediationTaskId,
            AutomatedRemediationRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return Reject<AutomatedRemediationResultDto?>();
        }
    }

    private sealed class RecordingAgileGovernanceStore : IAgileGovernanceStore
    {
        public List<(AgileCommand Command, IReadOnlyDictionary<string, object?> Parameters)> Commands { get; } = new();

        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
        public Task<AgileDashboardCounters> GetDashboardCountersAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new AgileDashboardCounters(0, 0, 0, 0, 0, 0));
        }
        public Task<IReadOnlyDictionary<string, object?>> GetCatalogAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyDictionary<string, object?>>(new Dictionary<string, object?>());
        }
        public Task<IReadOnlyDictionary<string, object?>> GetLookupsAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyDictionary<string, object?>>(new Dictionary<string, object?>());
        }
        public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(
            AgileReadModel model,
            IReadOnlyDictionary<string, object?>? parameters = null,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(Array.Empty<IReadOnlyDictionary<string, object?>>());
        }
        public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> GetPersonAgileRoleAssignmentsAsync(
            long? personId,
            string? tribe,
            int pageSize,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(Array.Empty<IReadOnlyDictionary<string, object?>>());
        }
        public Task ExecuteAsync(
            AgileCommand command,
            IReadOnlyDictionary<string, object?> parameters,
            CancellationToken cancellationToken = default
        )
        {
            Commands.Add((command, new Dictionary<string, object?>(parameters)));
            return Task.CompletedTask;
        }
    }
}
