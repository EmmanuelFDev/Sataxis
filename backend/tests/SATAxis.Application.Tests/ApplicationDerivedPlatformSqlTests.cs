using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ApplicationDerivedPlatformSqlTests
{
    [Fact]
    public void PlatformSelectionIsRejectedByApplicationWriteContracts()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = new SaveBusinessApplicationRequest("APP", "Aplicación", "", "Medium", null, null, "Active", "OnDemand");
        var json = JsonSerializer.SerializeToNode(request, options)!.AsObject();
        Assert.False(json.ContainsKey("technicalPlatformIds"));
        json["technicalPlatformIds"] = JsonSerializer.SerializeToNode(new[] { Guid.NewGuid() });
        Assert.Throws<JsonException>(() => json.Deserialize<SaveBusinessApplicationRequest>(options));
        Assert.DoesNotContain(typeof(PutBusinessApplicationRequest).GetProperties(), property => property.Name == "TechnicalPlatformIds");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PlatformsFollowPersistedConnectorsWithoutDuplicatesOrSeparateConfiguration()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid applicationId;
        LocalModelChangeTestActor actor;
        Guid[] platformIds;
        Guid[] connectorIds;
        await using (var db = fixture.CreateContext())
        {
            await ApplicationModelSqlTestPolicies.UseImmediateAsync(db);
            var platforms = new[]
            {
                new TechnicalPlatform { Code = "AD", Name = "Directorio" },
                new TechnicalPlatform { Code = "SQL", Name = "SQL" }
            };
            db.AddRange(platforms);
            await db.SaveChangesAsync();
            var connections = platforms.Select((platform, index) => new TechnicalConnection
                { Code = $"T{index}", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id }).ToArray();
            db.AddRange(connections);
            await db.SaveChangesAsync();
            var connectors = Enumerable.Range(0, 3).Select(index => new Connector
                { Code = $"C{index}", Name = "Conector de prueba", TechnicalConnectionId = connections[index == 2 ? 1 : 0].Id }).ToArray();
            db.AddRange(connectors);
            await db.SaveChangesAsync();
            platformIds = platforms.Select(platform => platform.PublicId).ToArray();
            connectorIds = connectors.Select(connector => connector.PublicId).ToArray();
            var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
            db.BusinessApplications.Add(application);
            await db.SaveChangesAsync();
            applicationId = application.PublicId;
            actor = await LocalModelChangeTestActor.CreateAsync(db);
        }

        await AssertPlatformsAsync([]);
        foreach (var connectorId in connectorIds)
        {
            await using var writer = fixture.CreateContext();
            var audit = PartialUpdateSqlFixture.Audit(writer);
            var service = new BusinessApplicationManagementService(writer, audit,
                new AccessChangeTaskApplicationService(writer, actor.ForSubmission(), audit: audit), new AccessImpactPopulationQuery(writer));
            await service.CreateConnectorAsync(applicationId, new(connectorId) { OperationReason = "Asociar Conector" });
        }

        await AssertPlatformsAsync(platformIds);
        // Retirar un Conector conserva su Plataforma mientras otro la siga usando.
        await RetireConnectorAsync(connectorIds[0]);
        await AssertPlatformsAsync(platformIds);
        await RetireConnectorAsync(connectorIds[1]);
        await AssertPlatformsAsync([platformIds[1]]);
        await RetireConnectorAsync(connectorIds[2]);
        await AssertPlatformsAsync([]);

        await using (var db = fixture.CreateContext())
        {
            var links = await db.BusinessApplicationConnectors.IgnoreQueryFilters().ToListAsync();
            Assert.Equal(3, links.Count);
            Assert.All(links, link => Assert.True(link.IsDeleted));
            Assert.Equal(3, await db.Connectors.CountAsync());
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            Assert.Equal(6, await db.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.Applied));
        }

        async Task AssertPlatformsAsync(Guid[] expected)
        {
            await using var db = fixture.CreateContext();
            var service = new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db));
            var application = (await service.GetAsync(applicationId))!;
            Assert.Equal(expected.Order(), application.TechnicalPlatformPublicIds.Order());
        }

        async Task RetireConnectorAsync(Guid connectorId)
        {
            await using var db = fixture.CreateContext();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var lifecycle = new TechnicalCatalogLifecycleService(db, audit,
                new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit), new AccessImpactPopulationQuery(db));
            await lifecycle.DeleteBusinessApplicationConnectorAsync(applicationId, connectorId, operationReason: "Retirar Conector");
        }
    }
}
