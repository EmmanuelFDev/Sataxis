using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Agile;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConfigurationAcceptsCrossApplicationContainerAndKeepsPhysicalValidationThroughHttp()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var agileRole = seeds.Single(seed => seed.Kind == "Role");
        var chapter = seeds.Single(seed => seed.Kind == "Chapter");
        var guild = seeds.Single(seed => seed.Kind == "Guild");
        var container = new TechnicalRole { Code = "CONTENEDOR", Name = "Contenedor transversal" };
        var physicalRoles = new List<TechnicalRole>();
        var applications = new List<BusinessApplication>();
        await using (var db = fixture.CreateContext())
        {
            db.Add(container);
            for (var index = 0; index < 2; index++)
            {
                var platform = new TechnicalPlatform { Code = $"PLAT{index}", Name = $"Plataforma {index}" };
                var application = new BusinessApplication { Code = $"APP{index}", Name = $"Aplicación {index}" };
                db.AddRange(platform, application);
                await db.SaveChangesAsync();
                var connection = new TechnicalConnection { Code = $"CONN{index}", Name = $"Conexión {index}",
                    TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
                db.Add(connection);
                await db.SaveChangesAsync();
                var connector = new Connector { Code = $"C{index}", Name = $"Conector {index}", TechnicalConnectionId = connection.Id };
                db.Add(connector);
                await db.SaveChangesAsync();
                var role = new TechnicalRole { Code = $"R{index}", Name = $"Rol {index}",
                    MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                    BusinessApplicationId = application.Id, ConnectorId = connector.Id };
                db.AddRange(role, new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
                await db.SaveChangesAsync();
                db.Add(new TechnicalRoleComposition { ReceivingTechnicalRoleId = container.Id,
                    ContributingTechnicalRoleId = role.Id });
                physicalRoles.Add(role);
                applications.Add(application);
            }
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var request = new SaveAgileStructureRoleConfigurationRequest("Chapter", chapter.PublicId, agileRole.PublicId,
            null, null, [container.PublicId], [], "Prueba de contenedor transversal");
        var response = await fixture.Client.PostAsJsonAsync("/api/agile/structureroleconfigurations", request);
        response.EnsureSuccessStatusCode();
        var saved = await response.Content.ReadFromJsonAsync<AgileStructureRoleConfigurationItem>();
        Assert.NotNull(saved);
        Assert.Equal([container.PublicId], saved.TechnicalRoleIds);
        await using (var db = fixture.CreateContext())
        {
            var configuration = await db.AgileStructureRoleConfigurations.SingleAsync(item => item.PublicId == saved.Id);
            var task = await db.ExecutionQueueItems.SingleAsync(item => item.Id == configuration.ExecutionQueueItemId);
            var after = JsonNode.Parse(task.PayloadJson)!["afterJson"]!.GetValue<string>();
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                .ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configuration.Id, after, task.Id);
        }
        await using (var db = fixture.CreateContext())
        {
            var savedConfiguration = await db.AgileStructureRoleConfigurations.SingleAsync(item => item.PublicId == saved.Id);
            Assert.Equal("Activo", savedConfiguration.Status);
            Assert.Equal(container.Id, (await db.AgileStructureRoleTechnicalRoles.SingleAsync()).TechnicalRoleId);
            Assert.Equal(2, (await new TechnicalRoleGraphResolutionService(db).ResolveDestinationsAsync([container.Id]))[container.Id].Count);
            (await db.TechnicalRoles.SingleAsync(item => item.Id == container.Id)).Status = "Inactive";
            (await db.BusinessApplications.SingleAsync(item => item.Id == applications[0].Id)).Status = "Inactive";
            await db.SaveChangesAsync();
        }
        var inactiveContainer = request with { StructureType = "Guild", StructureId = guild.PublicId };
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Client.PostAsJsonAsync("/api/agile/structureroleconfigurations", inactiveContainer)).StatusCode);
        var invalidPhysical = inactiveContainer with { TechnicalRoleIds = [physicalRoles[0].PublicId] };
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Client.PostAsJsonAsync("/api/agile/structureroleconfigurations", invalidPhysical)).StatusCode);
        await using var finalDb = fixture.CreateContext();
        Assert.Single(await finalDb.AgileStructureRoleConfigurations.ToListAsync());
    }
}
