using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ApplicationCreationConnectorSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CreatePersistsConnectorsAndReturnsDerivedPlatformsInOneRequest()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await StartAsync(fixture);

        Assert.Equal(HttpStatusCode.Created, await CreateAsync(fixture, seed, seed.Connectors));
        using var response = JsonDocument.Parse(fixture.LastResponseBody);
        var applicationId = response.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(seed.Platforms.Order(), response.RootElement.GetProperty("technicalPlatformIds")
            .EnumerateArray().Select(item => item.GetGuid()).Order());

        await using var db = fixture.CreateContext();
        var application = await db.BusinessApplications.SingleAsync();
        Assert.Equal(applicationId, application.PublicId);
        Assert.Equal(seed.Connectors.Order(), (await db.BusinessApplicationConnectors
            .Select(link => link.Connector!.PublicId).ToArrayAsync()).Order());
        Assert.Single(await db.BusinessApplicationBusinessProcesses.ToListAsync());
        Assert.Equal(3, await db.AuditLogs.CountAsync(item => item.Action == "BusinessApplicationConnectorCreated"));
        Assert.Equal(1, await db.AuditLogs.CountAsync(item => item.Action == "BusinessApplicationCreated"));

        // Los Conectores de una Aplicación existente conservan su contrato de asociación.
        var patch = JsonSerializer.Serialize(new { rowVersion = Convert.ToBase64String(application.RowVersion),
            changes = new { connectorIds = Array.Empty<Guid>() } });
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch,
            $"/api/applications/{applicationId}", patch));
        Assert.Equal(3, await db.BusinessApplicationConnectors.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InvalidSelectionRollsBackApplicationProcessesConnectorsAndAuditAndCanBeRetried()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await StartAsync(fixture);
        var valid = seed.Connectors[0];
        // El Conector válido se procesa primero: una falla posterior debe deshacer también ese vínculo.
        foreach (var selection in new Guid[][]
        {
            [valid, Guid.NewGuid()], [valid, seed.DeletedConnector], [valid, valid], [Guid.Empty]
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(fixture, seed, selection));
            await using var db = fixture.CreateContext();
            Assert.Empty(await db.BusinessApplications.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await db.BusinessApplicationConnectors.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await db.AuditLogs.Where(item => item.Action == "BusinessApplicationCreated"
                || item.Action == "BusinessApplicationConnectorCreated").ToListAsync());
        }

        Assert.Equal(HttpStatusCode.Created, await CreateAsync(fixture, seed, [valid]));
        await using var check = fixture.CreateContext();
        Assert.Single(await check.BusinessApplications.ToListAsync());
        Assert.Single(await check.BusinessApplicationConnectors.ToListAsync());
        Assert.Equal(4, await check.Connectors.IgnoreQueryFilters().CountAsync());
    }

    private static Task<HttpStatusCode> CreateAsync(PartialUpdateSqlFixture fixture, Seed seed, Guid[] connectors)
        => fixture.SendAsync(HttpMethod.Post, "/api/applications", JsonSerializer.Serialize(
            new SaveBusinessApplicationRequest("APP", "Aplicación nueva", "", "Medium", null, null,
                "Active", "OnDemand", [seed.Process], connectors), new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private static async Task StartAsync(PartialUpdateSqlFixture fixture)
    {
        await fixture.StartAsync(services =>
        {
            var db = services.GetRequiredService<SataxisDbContext>();
            return new BusinessApplicationsController(null!, null!,
                new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db)), null!, null!);
        });
        fixture.SetRole(PartialUpdateSqlFixture.CurrentUser().Roles.Single());
    }

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        await ApplicationModelSqlTestPolicies.UseImmediateAsync(db);
        var platforms = new[] { new TechnicalPlatform { Code = "AD", Name = "Directorio" },
            new TechnicalPlatform { Code = "SQL", Name = "SQL" } };
        var process = new BusinessProcess { Code = "PROCESO", Name = "Proceso de prueba" };
        db.AddRange(platforms);
        db.Add(process);
        await db.SaveChangesAsync();
        var connections = platforms.Select((platform, index) => new TechnicalConnection {
            Code = $"CN{index}", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id }).ToArray();
        db.AddRange(connections);
        await db.SaveChangesAsync();
        var connectors = Enumerable.Range(0, 4).Select(index => new Connector {
            Code = $"C{index}", Name = "Conector de prueba", TechnicalConnectionId = connections[index < 2 ? 0 : 1].Id }).ToArray();
        db.AddRange(connectors);
        await db.SaveChangesAsync();
        db.Remove(connectors[3]);
        await db.SaveChangesAsync();
        return new Seed(platforms.Select(item => item.PublicId).ToArray(),
            connectors.Take(3).Select(item => item.PublicId).ToArray(), connectors[3].PublicId, process.PublicId);
    }

    private sealed record Seed(Guid[] Platforms, Guid[] Connectors, Guid DeletedConnector, Guid Process);
}
