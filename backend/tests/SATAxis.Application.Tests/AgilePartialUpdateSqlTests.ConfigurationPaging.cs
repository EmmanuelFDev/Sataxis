using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConfigurationTableReturnsCountsAndPointHttpReadKeepsTheCompleteComposition()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var chapter = (await SeedAsync(fixture)).Single(seed => seed.Kind == "Chapter");
        Guid selectedId;
        Guid[] technicalIds;
        await using (var db = fixture.CreateContext())
        {
            var roles = Enumerable.Range(1, 137).Select(index => new AgileRole
            {
                Code = $"PAG-CONFIG-{index:D3}", Name = $"Rol contextual {index:D3}", Status = "Activo"
            }).ToArray();
            var technical = Enumerable.Range(1, 5).Select(index => new TechnicalRole
            {
                Code = $"CONT-{index}", Name = $"Contenedor {index}", Status = "Active"
            }).ToArray();
            db.AddRange(roles); db.AddRange(technical); await db.SaveChangesAsync();
            var configurations = roles.Select(role => new AgileStructureRoleConfiguration
            {
                AgileRoleId = role.Id, StructureType = "Chapter", ChapterId = chapter.Id, Status = "Activo"
            }).ToArray();
            db.AddRange(configurations); await db.SaveChangesAsync();
            db.AddRange(configurations.SelectMany(configuration => technical.Select(role => new AgileStructureRoleTechnicalRole
            {
                AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = role.Id
            })));
            await db.SaveChangesAsync();
            selectedId = configurations[^1].PublicId;
            technicalIds = technical.Select(role => role.PublicId).Order().ToArray();

            var table = await Service(db).SearchStructureRoleConfigurationsAsync(
                "Chapter", chapter.PublicId, null, "PAG-CONFIG-", 1, 100, sortBy: "agileRole");
            Assert.Equal(137, table.Total);
            Assert.Equal(100, table.Items.Count);
            Assert.DoesNotContain(table.Items, item => item.Id == selectedId);
            Assert.All(table.Items, item =>
            {
                Assert.Equal(5, item.TechnicalRoleCount);
                Assert.Equal(0, item.TechnicalPermissionCount);
                Assert.Empty(item.TechnicalRoleIds);
                Assert.Empty(item.TechnicalPermissionIds);
            });
        }
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var response = await fixture.Client.GetAsync($"/api/agile/structureroleconfigurations/{selectedId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = document.RootElement;
        Assert.Equal(selectedId, item.GetProperty("id").GetGuid());
        Assert.Equal(5, item.GetProperty("technicalRoleCount").GetInt32());
        Assert.Equal(technicalIds, item.GetProperty("technicalRoleIds").EnumerateArray().Select(value => value.GetGuid()).Order().ToArray());
        Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("rowVersion").GetString()));
        Assert.Equal(HttpStatusCode.NotFound,
            (await fixture.Client.GetAsync($"/api/agile/structureroleconfigurations/{Guid.NewGuid()}")).StatusCode);
        await using (var db = fixture.CreateContext())
        {
            var deleted = await db.AgileStructureRoleConfigurations.SingleAsync(configuration => configuration.PublicId == selectedId);
            deleted.IsDeleted = true;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound,
            (await fixture.Client.GetAsync($"/api/agile/structureroleconfigurations/{selectedId}")).StatusCode);
    }
}
