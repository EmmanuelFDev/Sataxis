using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Certification;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.DynamicQueries;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationItemPlatformContextSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveryItemsKeepEachEvaluatedPlatformWithoutAccountOrAccessAndAfterCatalogRetirement()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);

        await using (var db = fixture.CreateContext())
        {
            var service = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
                null!, null!, null!, PartialUpdateSqlFixture.CurrentUser());
            // Ejecuta el productor real de ítems sin Cuenta, sin contactar ningún Conector externo.
            var method = typeof(CertificationCampaignApplicationService).GetMethod(
                "BuildDiscoveryCoverageEvaluationsAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            IReadOnlyList<AccountDiscoveryCoverage> coverage =
            [
                new(seed.PersonPublicId, seed.ConnectorPublicId, [], "Failed",
                    "No se pudo completar el descubrimiento en la Plataforma A.", "Test", 0, 0),
                new(seed.PersonPublicId, seed.OtherConnectorPublicId, [], "Failed",
                    "No se pudo completar el descubrimiento en la Plataforma B.", "Test", 0, 0)
            ];
            var evaluations = await (Task<IReadOnlyList<CertificationEvaluation>>)method!.Invoke(
                service, [coverage, CancellationToken.None])!;
            Assert.Equal(2, evaluations.Count);
            var run = await db.CertificationCampaignRuns.SingleAsync(x => x.PublicId == seed.RunPublicId);
            db.CertificationItems.AddRange(CertificationItemBuilder.Build(
                run.CertificationCampaignId, run, evaluations, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var items = await db.CertificationItems.AsNoTracking().OrderBy(x => x.SequenceNumber).ToListAsync();
            Assert.Equal(2, items.Count);
            Assert.Single(items.Select(x => x.CertificationCampaignRunId).Distinct());
            Assert.Equal(2, items.Select(x => x.TechnicalPlatformId).Distinct().Count());
            Assert.Empty(await db.Accounts.ToListAsync());
            Assert.Empty(await db.ConnectorRuns.ToListAsync());
            Assert.All(items, item =>
            {
                Assert.Null(item.AccountId);
                Assert.Null(item.BusinessApplicationId);
                Assert.Null(item.TechnicalRoleId);
                Assert.Null(item.TechnicalPermissionId);
                Assert.Equal(CertificationAccessKinds.AccountDiscovery, item.AccessKind);
                Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, item.AccessComparisonResult);
                Assert.Equal(CertificationEvaluationVersions.Current, item.EvaluationVersion);
                var evaluation = CertificationEvaluationProjector.Project(item);
                Assert.Null(evaluation.FulfillmentTarget);
                Assert.Null(evaluation.RecipientResolution);
                Assert.False(evaluation.EvidenceAvailable);
                Assert.False(evaluation.Expected);
                Assert.False(evaluation.Observed);
                Assert.Equal(item.TechnicalPlatformId, evaluation.TechnicalPlatformId);
                Assert.Equal("AccountDiscoveryFailed", evaluation.EvaluationReasonCode);
            });

            var publicService = new CertificationService(db, PartialUpdateSqlFixture.Audit(db),
                PartialUpdateSqlFixture.CurrentUser());
            foreach (var platformId in new[] { seed.PlatformPublicId, seed.OtherPlatformPublicId })
            {
                var filtered = await QueryAsync(db, platformId);
                Assert.Equal(1L, filtered.PaginationInfo.RecordCount);
                var row = Assert.Single(filtered.Records);
                Assert.Equal(platformId, row["technicalPlatformId"]);
                var itemPublicId = Assert.IsType<Guid>(row["id"]);
                var projected = await publicService.GetPublicItemAsync(itemPublicId);
                Assert.NotNull(projected);
                Assert.Equal(platformId, projected!.TechnicalPlatformId);
                Assert.Equal(seed.RunPublicId, projected.CertificationCampaignRunId);
            }

            // Sólo prepara una baja de referencias en el fixture. No prueba ni autoriza
            // el flujo administrativo de eliminación y no modifica los ítems históricos.
            var connector = await db.Connectors.SingleAsync(x => x.PublicId == seed.ConnectorPublicId);
            connector.IsDeleted = true;
            (await db.TechnicalConnections.SingleAsync(x => x.Id == connector.TechnicalConnectionId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        Guid historicalItemPublicId;
        await using (var db = fixture.CreateContext())
        {
            var filtered = await QueryAsync(db, seed.PlatformPublicId);
            Assert.Equal(1L, filtered.PaginationInfo.RecordCount);
            var row = Assert.Single(filtered.Records);
            Assert.Equal(seed.PlatformPublicId, row["technicalPlatformId"]);
            historicalItemPublicId = Assert.IsType<Guid>(row["id"]);
            (await db.TechnicalPlatforms.SingleAsync(x => x.PublicId == seed.PlatformPublicId)).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(0L, (await QueryAsync(db, seed.PlatformPublicId)).PaginationInfo.RecordCount);
            var historical = await QueryAsync(db, seed.PlatformPublicId, includeDeletedReferences: true);
            Assert.Equal(1L, historical.PaginationInfo.RecordCount);
            Assert.Equal(seed.PlatformPublicId, Assert.Single(historical.Records)["technicalPlatformId"]);
            Assert.Equal(1L, (await QueryAsync(db, seed.OtherPlatformPublicId)).PaginationInfo.RecordCount);
            var projected = await new CertificationService(db, PartialUpdateSqlFixture.Audit(db),
                PartialUpdateSqlFixture.CurrentUser()).GetPublicItemAsync(historicalItemPublicId);
            Assert.NotNull(projected);
            Assert.Equal(seed.PlatformPublicId, projected!.TechnicalPlatformId);
            Assert.Equal(2, await db.CertificationItems.CountAsync());
        }
    }

    private static Task<DynamicEntitySearchResult> QueryAsync(
        SataxisDbContext db, Guid platform, bool includeDeletedReferences = false) =>
        new DynamicEntityQueryService<CertificationItem>(db, new DynamicEntityQueryOptions(), [])
            .SearchAsync<CertificationItemDynamicQueryDto>(new EntityGetManyDto
            {
                Fields = ["id", "technicalPlatformId", "sequenceNumber"],
                Filter = new QueryFilterGroupDto { Filters = [new QueryFilterParamDto
                {
                    Field = "technicalPlatformId", Operator = QueryFilterOperator.EQUAL,
                    Value = JsonSerializer.SerializeToElement(platform)
                }] },
                Order = [new() { Field = "sequenceNumber", Direction = QueryOrderDirection.ASC }],
                Pagination = new QueryPaginationDto { Page = 1, Size = 20 }, GetPaginationInfo = true,
                IncludeDeletedReferencedEntities = includeDeletedReferences
            });

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "CERT_PLATAFORMA_A", Name = "Plataforma A" };
        var otherPlatform = new TechnicalPlatform { Code = "CERT_PLATAFORMA_B", Name = "Plataforma B" };
        var person = new Person { EmployeeNumber = "CERT-CONTEXTO", FirstName = "Persona", LastName = "De prueba" };
        var campaign = new CertificationCampaign
        {
            Code = "CERT-CONTEXTO", Name = "Certificación de contexto", Type = "ByManager",
            ScopeJson = "{}", Status = CertificationCampaignStatuses.Completed, Schedule = "Completed"
        };
        db.AddRange(platform, otherPlatform, person, campaign);
        await db.SaveChangesAsync();

        var connection = new TechnicalConnection
        {
            Code = "CERT_CONEXION_A", Name = "Conexión A", TechnicalPlatformId = platform.Id
        };
        var otherConnection = new TechnicalConnection
        {
            Code = "CERT_CONEXION_B", Name = "Conexión B", TechnicalPlatformId = otherPlatform.Id
        };
        var run = new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id, RunNumber = "CERT-RUN-CONTEXTO",
            Status = CertificationCampaignRunStatuses.Verified, TriggerSource = "Test",
            StartedAt = DateTimeOffset.UtcNow, FinishedAt = DateTimeOffset.UtcNow,
            EvaluationVersion = CertificationEvaluationVersions.Current
        };
        db.AddRange(connection, otherConnection, run);
        await db.SaveChangesAsync();

        var connector = new Connector
        {
            Code = "CERT_CONECTOR_A", Name = "Conector A", TechnicalConnectionId = connection.Id
        };
        var otherConnector = new Connector
        {
            Code = "CERT_CONECTOR_B", Name = "Conector B", TechnicalConnectionId = otherConnection.Id
        };
        db.AddRange(connector, otherConnector);
        await db.SaveChangesAsync();
        return new Seed(person.PublicId, platform.PublicId, otherPlatform.PublicId,
            connector.PublicId, otherConnector.PublicId, run.PublicId);
    }

    private sealed record Seed(Guid PersonPublicId, Guid PlatformPublicId, Guid OtherPlatformPublicId,
        Guid ConnectorPublicId, Guid OtherConnectorPublicId, Guid RunPublicId);
}
