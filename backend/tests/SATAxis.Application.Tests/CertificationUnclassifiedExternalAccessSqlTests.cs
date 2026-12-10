using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationUnclassifiedExternalAccessSqlTests
{
    private const string Prefix = "SATAxisUnclassifiedTest_";

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ExternalGroupsRemainSupplementalAndPaginatedWithoutCertificationItems()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(ConnectionString(databaseName), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;

            Guid runPublicId;
            Guid firstConnectorId;
            Guid secondConnectorId;
            Guid personPublicId;
            Guid otherPersonPublicId;
            long personId;
            long platformId;
            long applicationId;
            long persistedRunId;
            long campaignId;
            await using (var setup = new SataxisDbContext(options))
            {
                var lifecycle = new DatabaseLifecycleService(setup, null!, new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance);
                await lifecycle.EnsureSchemaAsync();

                var platform = new TechnicalPlatform { Code = "AD-TEST", Name = "AD de prueba" };
                var application = new BusinessApplication { Code = "APP-TEST", Name = "Aplicación de prueba" };
                var person = new Person { EmployeeNumber = "CERT-TEST", FirstName = "Julián", LastName = "Acosta", Email = "julian.test@example.invalid" };
                var otherPerson = new Person { EmployeeNumber = "CERT-OTHER", FirstName = "Otra", LastName = "Persona", Email = "other.test@example.invalid" };
                var campaign = new CertificationCampaign { Code = "CERT-UNCLASSIFIED", Name = "Certificación de prueba" };
                setup.AddRange(platform, application, person, otherPerson, campaign);
                await setup.SaveChangesAsync();

                var connection = new TechnicalConnection { Code = "AD-TEST-CONNECTION", Name = "Conexión AD", TechnicalPlatformId = platform.Id };
                var secondConnection = new TechnicalConnection { Code = "AD-OTHER-CONNECTION", Name = "Otra conexión AD", TechnicalPlatformId = platform.Id };
                var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "jacosta", NormalizedUsername = "JACOSTA" };
                var otherAccount = new Account { PersonId = otherPerson.Id, TechnicalPlatformId = platform.Id, Username = "otra", NormalizedUsername = "OTRA" };
                var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-UNCLASSIFIED-1", Status = CertificationCampaignRunStatuses.PendingVerification };
                setup.AddRange(connection, secondConnection, account, otherAccount, run);
                await setup.SaveChangesAsync();
                run.ScopeSnapshotJson = JsonSerializer.Serialize(new
                {
                    personIds = new[] { person.Id },
                    accountIds = new[] { account.Id },
                    technicalPlatformIds = new[] { platform.Id }
                });

                var connector = new Connector { Code = "AD_TEST", Name = "Conector AD", TechnicalConnectionId = connection.Id };
                var secondConnector = new Connector { Code = "AD_OTHER", Name = "Otro conector AD", TechnicalConnectionId = secondConnection.Id };
                setup.Connectors.AddRange(connector, secondConnector);
                await setup.SaveChangesAsync();
                run.ScopeSnapshotJson = JsonSerializer.Serialize(new
                {
                    personIds = new[] { person.Id }, accountIds = new[] { account.Id },
                    technicalPlatformIds = new[] { platform.Id }, businessApplicationIds = new[] { application.Id },
                    personContexts = new[] { new CertificationPersonContextSnapshot(person.Id, person.PublicId, null,
                        person.FullName, person.EmployeeNumber, DateTimeOffset.UtcNow, [], [], []) },
                    technicalScopeApplications = new[] { new CertificationHierarchyTechnicalApplication(platform.Id,
                        platform.Code, platform.Name, application.Id, application.Code, application.Name, [connector.PublicId, secondConnector.PublicId]) }
                });
                var connectorRun = new ConnectorRun
                {
                    ConnectorId = connector.Id,
                    TechnicalConnectionId = connection.Id,
                    TechnicalPlatformId = platform.Id,
                    RunNumber = "AD-TEST-1",
                    Status = ConnectorRunStatuses.CompletedWithWarnings
                };
                var secondConnectorRun = new ConnectorRun
                {
                    ConnectorId = secondConnector.Id,
                    TechnicalConnectionId = secondConnection.Id,
                    TechnicalPlatformId = platform.Id,
                    RunNumber = "AD-OTHER-1",
                    Status = ConnectorRunStatuses.CompletedWithWarnings
                };
                setup.ConnectorRuns.AddRange(connectorRun, secondConnectorRun);
                await setup.SaveChangesAsync();
                run.EvidenceSourcesJson = JsonSerializer.Serialize(new[]
                {
                    new CertificationEvidenceSourceResult(connector.PublicId, connector.Code, connector.Name,
                        connection.Type, connectorRun.Status, connectorRun.PublicId, 1, 2, 0, 1,
                        DateTimeOffset.UtcNow, "Dos grupos externos", AbsenceEvidenceComplete: true),
                    new CertificationEvidenceSourceResult(secondConnector.PublicId, secondConnector.Code, secondConnector.Name,
                        secondConnection.Type, secondConnectorRun.Status, secondConnectorRun.PublicId, 1, 1, 0, 0,
                        DateTimeOffset.UtcNow, "Un grupo externo", AbsenceEvidenceComplete: true)
                });
                foreach (var distinguishedName in new[]
                {
                    "CN=723_TableroDeControl,OU=SATAxisPrueba,DC=nova,DC=com,DC=ar",
                    "CN=723_TableroDeControl,OU=Otro,DC=nova,DC=com,DC=ar"
                })
                {
                    setup.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess
                    {
                        ConnectorRunId = connectorRun.Id,
                        PersonId = person.Id,
                        AccountId = account.Id,
                        TechnicalPlatformId = platform.Id,
                        TechnicalAccessCode = "723_TableroDeControl",
                        TechnicalAccessName = "723_TableroDeControl",
                        ExternalTechnicalAccessId = distinguishedName,
                        Source = "ADAccessUnmapped"
                    });
                }
                setup.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess
                {
                    ConnectorRunId = secondConnectorRun.Id,
                    PersonId = person.Id,
                    AccountId = account.Id,
                    TechnicalPlatformId = platform.Id,
                    TechnicalAccessCode = "OTRO-CONECTOR",
                    BusinessApplicationId = application.Id,
                    ExternalTechnicalAccessId = "CN=OTRO-CONECTOR,DC=nova,DC=com,DC=ar",
                    Source = "ADAccessUnmapped"
                });
                setup.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess
                {
                    ConnectorRunId = connectorRun.Id,
                    PersonId = otherPerson.Id,
                    AccountId = otherAccount.Id,
                    TechnicalPlatformId = platform.Id,
                    TechnicalAccessCode = "OUT-OF-SCOPE",
                    ExternalTechnicalAccessId = "CN=OUT-OF-SCOPE,DC=nova,DC=com,DC=ar",
                    Source = "ADAccessUnmapped"
                });
                await setup.SaveChangesAsync();
                setup.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess
                {
                    ConnectorRunId = connectorRun.Id, AccountId = account.Id, PersonId = null,
                    TechnicalPlatformId = platform.Id, TechnicalAccessCode = "SIN-ATRIBUCION",
                    ExternalTechnicalAccessId = "sin-atribucion", Source = "SQLAmbiguous"
                });
                // La propiedad actual no puede reatribuir la evidencia de una ejecución histórica.
                account.PersonId = otherPerson.Id;
                person.FirstName = "Nombre posterior";
                await setup.SaveChangesAsync();
                runPublicId = run.PublicId;
                firstConnectorId = connector.PublicId;
                secondConnectorId = secondConnector.PublicId;
                personPublicId = person.PublicId;
                otherPersonPublicId = otherPerson.PublicId;
                personId = person.Id;
                platformId = platform.Id;
                applicationId = application.Id;
                persistedRunId = run.Id;
                campaignId = campaign.Id;
            }

            await using var db = new SataxisDbContext(options);
            var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser());
            var first = await service.GetUnclassifiedExternalAccessesAsync(runPublicId, 1, 1, firstConnectorId);
            var second = await service.GetUnclassifiedExternalAccessesAsync(runPublicId, 2, 1, firstConnectorId);
            var otherConnector = await service.GetUnclassifiedExternalAccessesAsync(runPublicId, 1, 1, secondConnectorId);
            var allConnectors = await service.GetUnclassifiedExternalAccessesAsync(runPublicId, 1, 25);
            var unknownConnector = await service.GetUnclassifiedExternalAccessesAsync(runPublicId, 1, 25, Guid.NewGuid());
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal(3, first.TotalCount);
            Assert.Equal(3, second.TotalCount);
            Assert.Equal(1, otherConnector?.TotalCount);
            Assert.Equal("OTRO-CONECTOR", Assert.Single(otherConnector!.Items).AccessCode);
            Assert.Equal(4, allConnectors?.TotalCount);
            Assert.Equal(0, unknownConnector?.TotalCount);
            Assert.Equal("jacosta", Assert.Single(first.Items).AccountName);
            Assert.Equal("Julián Acosta", first.Items[0].PersonName);
            Assert.Equal("Sin correspondencia", first.Items[0].Classification);
            Assert.NotEqual(first.Items[0].ExternalReference, Assert.Single(second.Items).ExternalReference);
            Assert.NotEqual(first.Items[0].Id, second.Items[0].Id);
            var scoped = await service.GetUnclassifiedExternalAccessesAsync(runPublicId, 1, 1, personId: personPublicId);
            Assert.Equal(3, scoped?.TotalCount);
            Assert.Equal("Julián Acosta", Assert.Single(scoped!.Items).PersonName);
            Assert.Null(await service.GetUnclassifiedExternalAccessesAsync(runPublicId, personId: otherPersonPublicId));
            var globalUnattributed = Assert.Single(allConnectors!.Items, item => item.AccessCode == "SIN-ATRIBUCION");
            Assert.Equal("Sin Identidad asociada", globalUnattributed.PersonName);
            Assert.Equal("Correspondencia ambigua", globalUnattributed.Classification);
            Assert.Empty(await db.CertificationItems.ToListAsync());
            Assert.Empty(await db.AccessDeviations.ToListAsync());
            var unauthorized = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, new TestUser(false));
            Assert.Null(await unauthorized.GetUnclassifiedExternalAccessesAsync(runPublicId));
            Assert.Null(await unauthorized.GetUnclassifiedExternalAccessesAsync(runPublicId, personId: personPublicId));

            db.CertificationItems.Add(new CertificationItem
            {
                CertificationCampaignId = campaignId, CertificationCampaignRunId = persistedRunId, SequenceNumber = 1,
                PersonId = personId, TechnicalPlatformId = platformId, BusinessApplicationId = applicationId,
                AccessKind = CertificationAccessKinds.TechnicalPermission, AccessCode = "CATALOGADO",
                AccessDisplayName = "Acceso catalogado", AccessComparisonResult = CertificationAccessComparisonResults.Compliant
            });
            await db.SaveChangesAsync();
            var personDetail = await service.GetPersonAccessDetailAsync(runPublicId, personPublicId);
            Assert.NotNull(personDetail);
            var applications = new[] { new CertificationHierarchyTechnicalApplication(platformId, "AD-TEST", "AD de prueba",
                applicationId, "APP-TEST", "Aplicación de prueba", [firstConnectorId, secondConnectorId]) };
            var route = Assert.Single(CertificationHierarchyProjection.SearchPersonRoutes(runPublicId, "Julián", 1, 10,
                personDetail.Accesses, [personDetail.PersonResult], applications, []).Items);
            var wideEvidence=new string('x',6_100_000);
            await db.CertificationItems.Where(item=>item.CertificationCampaignRunId==persistedRunId).ExecuteUpdateAsync(update=>update
                .SetProperty(item=>item.ExpectedAccessSourcesJson,wideEvidence)
                .SetProperty(item=>item.EffectiveCapabilitiesSnapshotJson,wideEvidence));
            await db.Database.OpenConnectionAsync();
            var measuredConnection=(SqlConnection)db.Database.GetDbConnection();
            measuredConnection.StatisticsEnabled=true;measuredConnection.ResetStatistics();
            var branch = await service.GetUnclassifiedExternalAccessesAsync(runPublicId, personId: personPublicId, nodeKey: route.RouteKey);
            Assert.Equal("OTRO-CONECTOR", Assert.Single(branch!.Items).AccessCode);
            Assert.True(Assert.IsType<long>(measuredConnection.RetrieveStatistics()["BytesReceived"])<4_000_000,
                "Resolver la rama No catalogada no debe descargar las evaluaciones ni su evidencia.");
            var uppercaseBranch=await service.GetUnclassifiedExternalAccessesAsync(runPublicId,personId:personPublicId,nodeKey:route.RouteKey.ToUpperInvariant());
            Assert.Equal("OTRO-CONECTOR",Assert.Single(uppercaseBranch!.Items).AccessCode);
            Assert.Null(await service.GetUnclassifiedExternalAccessesAsync(runPublicId, personId: personPublicId, nodeKey: "otra-rama"));
            Assert.Equal(1, await db.CertificationItems.CountAsync());
            Assert.Empty(await db.AccessDeviations.ToListAsync());
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(ConnectionString(databaseName));
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
            }
        }
    }

    private static string ConnectionString(string databaseName) => new SqlConnectionStringBuilder
    {
        DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
        Encrypt = false, ConnectTimeout = 10
    }.ConnectionString;

    private static async Task ExecuteMasterAsync(string databaseName, string sql)
    {
        if (!databaseName.StartsWith(Prefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(databaseName[Prefix.Length..], "N", out _))
        {
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        }
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class TestUser(bool administrator = true) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "certification-unclassified-test";
        public IReadOnlyList<string> Roles => administrator ? new[] { SysRoleCodes.SuperAdministrator } : Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string CorrelationId => "CERT-UNCLASSIFIED-TEST";
        public string RequestPath => string.Empty;
        public string HttpMethod => "GET";
        public string UserAgent => "Prueba SATAxis";
    }
}
