using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.DynamicQueries;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class DetectedAccountPlatformContextSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PlatformFilterProjectionOrderingAndHistoricalContextRemainAvailable()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
                WHERE parent_object_id = OBJECT_ID(N'sataxis.DetectedAccount')
                  AND referenced_object_id = OBJECT_ID(N'sataxis.TechnicalPlatform')
                """).SingleAsync());
            var first = await QueryAsync(db, seed.PlatformPublicId, page: 1);
            var second = await QueryAsync(db, seed.PlatformPublicId, page: 2);
            Assert.Equal(2L, first.PaginationInfo.RecordCount);
            Assert.Equal("catalogada", Assert.Single(first.Records)["externalId"]);
            Assert.Equal("sin-catalogar", Assert.Single(second.Records)["externalId"]);
            Assert.Equal(seed.AccountPublicId, Assert.Single(first.Records)["accountId"]);
            Assert.Null(Assert.Single(second.Records)["accountId"]);
            Assert.Null(Assert.Single(first.Records)["personId"]);
            Assert.Equal(1L, (await QueryAsync(db, seed.OtherPlatformPublicId)).PaginationInfo.RecordCount);

            var all = await Service(db).SearchAsync<DetectedAccountDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = ["technicalPlatformId", "externalId"],
                Order = [new() { Field = "technicalPlatformId", Direction = QueryOrderDirection.ASC }]
            });
            Assert.Equal(3, all.Records.Count);
            Assert.Equal(2, all.Records.Count(x => Equals(x["technicalPlatformId"], seed.PlatformPublicId)));
            (await db.ConnectorRuns.SingleAsync(x => x.Id == seed.RunId)).IsDeleted = true;
            (await db.TechnicalConnections.SingleAsync(x => x.Id == seed.ConnectionId)).IsDeleted = true;
            (await db.Accounts.SingleAsync(x => x.Id == seed.AccountId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var result = await QueryAsync(db, seed.PlatformPublicId);
            Assert.Equal(2L, result.PaginationInfo.RecordCount);
            Assert.Null(Assert.Single(result.Records)["accountId"]);
            var includingReferences = await QueryAsync(db, seed.PlatformPublicId, includeDeletedReferences: true);
            Assert.Equal(seed.AccountPublicId, Assert.Single(includingReferences.Records)["accountId"]);
            var all = await Service(db).SearchAsync<DetectedAccountDynamicQueryDto>(new EntityGetManyDto());
            Assert.All(all.Records, x =>
            {
                Assert.DoesNotContain("rawJson", x.Keys);
                Assert.DoesNotContain("technicalConnection", x.Keys);
                Assert.DoesNotContain("technicalPlatform", x.Keys);
            });
            (await db.TechnicalPlatforms.SingleAsync(x => x.Id == seed.PlatformId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(0L, (await QueryAsync(db, seed.PlatformPublicId)).PaginationInfo.RecordCount);
            Assert.Equal(2L, (await QueryAsync(db, null)).PaginationInfo.RecordCount);
            Assert.Equal(2L, (await QueryAsync(db, seed.PlatformPublicId, includeDeletedReferences: true)).PaginationInfo.RecordCount);
            (await db.DetectedAccounts.SingleAsync(x => x.ExternalId == "catalogada")).IsDeleted = true;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(1L, (await QueryAsync(db, seed.PlatformPublicId, includeDeletedReferences: true)).PaginationInfo.RecordCount);
            Assert.Equal(2L, (await QueryAsync(db, seed.PlatformPublicId, includeDeletedReferences: true, includeDeleted: true)).PaginationInfo.RecordCount);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationUsesTheHistoricalRunPlatformForTheCataloguedAccountWithoutAnOwner()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            // La conexión y la Cuenta ya están en B. La evidencia conserva A,
            // incluso si la conexión fue eliminada lógicamente.
            (await db.TechnicalConnections.SingleAsync(x => x.Id == seed.ConnectionId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var service = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
                PartialUpdateSqlFixture.Audit(db), null!, null!, PartialUpdateSqlFixture.CurrentUser());
            var evidence = new CertificationEvidencePreparationResult(true, DateTimeOffset.UtcNow,
                [new CertificationEvidenceSourceResult(seed.ConnectorPublicId, "CONECTOR_A", "Conector A",
                    "SqlServer", "Completed", seed.RunPublicId, 2, 2, 0, 0, DateTimeOffset.UtcNow,
                    "Evidencia de prueba", AbsenceEvidenceComplete: true)], [], []);
            // Se prueba el consumidor de la evidencia ya persistida, sin volver a ejecutar
            // el Conector ni cambiar el contrato del servicio para facilitar la prueba.
            var method = typeof(CertificationCampaignApplicationService).GetMethod("BuildFactsAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var pending = Assert.IsAssignableFrom<Task<IReadOnlyList<CertificationAccessFact>>>(
                method.Invoke(service, [CertificationScope.All, evidence, CancellationToken.None, null]));
            var orphan = Assert.Single((await pending).Where(x => x.IsOrphan));
            Assert.Equal(seed.AccountId, orphan.AccountId);
            Assert.Equal(seed.PlatformId, orphan.TechnicalPlatformId);
            Assert.Null(orphan.PersonId);
            Assert.Equal("catalogada", orphan.AccessDisplayName);
        }
    }

    private static DynamicEntityQueryService<DetectedAccount> Service(SataxisDbContext db) =>
        new(db, new DynamicEntityQueryOptions { MaximumExplicitExpands = 1 }, []);

    private static Task<DynamicEntitySearchResult> QueryAsync(SataxisDbContext db, Guid? platform, int page = 1,
        bool includeDeletedReferences = false, bool includeDeleted = false) =>
        Service(db).SearchAsync<DetectedAccountDynamicQueryDto>(new EntityGetManyDto
        {
            Fields = ["technicalPlatformId", "externalId", "accountId", "personId"],
            Filter = new QueryFilterGroupDto { Filters = [new QueryFilterParamDto
            {
                Field = "technicalPlatformId", Operator = QueryFilterOperator.EQUAL,
                Value = JsonSerializer.SerializeToElement(platform)
            }] },
            Order = [new() { Field = "externalId", Direction = QueryOrderDirection.ASC }],
            Pagination = new QueryPaginationDto { Page = page, Size = 1 }, GetPaginationInfo = true,
            IncludeDeletedReferencedEntities = includeDeletedReferences, IncludeDeleted = includeDeleted
        });

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "PLATAFORMA_A", Name = "Plataforma A" };
        var other = new TechnicalPlatform { Code = "PLATAFORMA_B", Name = "Plataforma B" };
        db.AddRange(platform, other);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONEXION_A", Name = "Conexión A", TechnicalPlatformId = platform.Id };
        var otherConnection = new TechnicalConnection { Code = "CONEXION_B", Name = "Conexión B", TechnicalPlatformId = other.Id };
        var account = new Account { Username = "catalogada", TechnicalPlatformId = platform.Id };
        db.AddRange(connection, otherConnection, account);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONECTOR_A", Name = "Conector A", TechnicalConnectionId = connection.Id };
        var otherConnector = new Connector { Code = "CONECTOR_B", Name = "Conector B", TechnicalConnectionId = otherConnection.Id };
        db.AddRange(connector, otherConnector);
        await db.SaveChangesAsync();
        var run = new ConnectorRun { RunNumber = "EJECUCION_A", ConnectorId = connector.Id, TechnicalConnectionId = connection.Id, TechnicalPlatformId = platform.Id };
        db.Add(run);
        await db.SaveChangesAsync();
        // Se simula el futuro cambio sólo en la preparación SQL, sin habilitar la API.
        connection.TechnicalPlatformId = other.Id;
        account.TechnicalPlatformId = other.Id;
        await db.SaveChangesAsync();
        var otherRun = new ConnectorRun { RunNumber = "EJECUCION_B", ConnectorId = connector.Id, TechnicalConnectionId = connection.Id, TechnicalPlatformId = other.Id };
        db.Add(otherRun);
        await db.SaveChangesAsync();
        db.AddRange(
            new DetectedAccount { ConnectorRunId = run.Id, AccountId = account.Id, ExternalId = "catalogada", Username = "catalogada" },
            new DetectedAccount { ConnectorRunId = run.Id, ExternalId = "sin-catalogar", Username = "sin-catalogar" },
            new DetectedAccount { ConnectorRunId = otherRun.Id, ExternalId = "otra", Username = "otra" });
        await db.SaveChangesAsync();
        return new Seed(platform.Id, platform.PublicId, other.PublicId, connection.Id, run.Id, run.PublicId,
            connector.PublicId, account.Id, account.PublicId);
    }

    private sealed record Seed(long PlatformId, Guid PlatformPublicId, Guid OtherPlatformPublicId, long ConnectionId,
        long RunId, Guid RunPublicId, Guid ConnectorPublicId, long AccountId, Guid AccountPublicId);
}
