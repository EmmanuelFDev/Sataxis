using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorRunQueuesItsPersistedReferenceAndRejectsUnavailableConnectors()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureCertificationAsync(fixture, seed);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), new TestProtector(),
                audit, NullLogger<ConnectorCaptureService>.Instance);
            return new ConnectorsController(new ConnectorService(db, capture), new ExecutionQueueService(db),
                null!, PreviewLifecycle(db), new CrudService<Connector>(db, audit), null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        await using var verify = fixture.CreateContext();
        var connector = await verify.Connectors.SingleAsync(x => x.Id == seed.Connector);
        var response = await fixture.SendAsync(HttpMethod.Post,
            $"/api/connectors/{connector.PublicId}/run", "{\"dryRun\":true,\"triggeredBy\":\"Prueba de referencia\"}");
        Assert.True(response == HttpStatusCode.Accepted, fixture.LastResponseBody);
        var job = await verify.ExecutionQueueItems.SingleAsync();
        Assert.Equal(nameof(Connector), job.EntityType);
        Assert.Equal(connector.Id, job.EntityId);
        using var payload = JsonDocument.Parse(job.PayloadJson);
        Assert.Equal(connector.PublicId, payload.RootElement.GetProperty("connectorId").GetGuid());
        connector.IsDeleted = true;
        await verify.SaveChangesAsync();
        foreach (var unavailableId in new[] { connector.PublicId, Guid.NewGuid() })
            Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Post,
                $"/api/connectors/{unavailableId}/run", "{\"dryRun\":true}"));
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
    }
}
