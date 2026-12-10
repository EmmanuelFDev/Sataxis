using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData("Tribe"), InlineData("Squad"), InlineData("Chapter"), InlineData("Guild"), Trait("Category", "LiveConnector")]
    public async Task AgileEvent194StartsAfterTheWholeHttpProposalAndDoesNotRepeatOnApplication(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture); var seed = seeds.Single(x => x.Kind == kind);
        await fixture.StartAsync(provider => new AgileEnterpriseController(Service(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        await using var db = fixture.CreateContext();
        var response = await fixture.SendAsync(HttpMethod.Patch, Route(seed), Patch(await VersionAsync(db, seed),
            new JsonObject { ["name"] = "Nombre visible de prueba" }, "Motivo privado de Agile"));
        Assert.True(response == HttpStatusCode.OK, fixture.LastResponseBody);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "Agile" + kind && x.EntityId == seed.Id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AfterJson;
        await ApplyAsync(db, seed, after, task.Id); await ApplyAsync(db, seed, after, task.Id);
        task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == seed.PublicId).ToArrayAsync());
        Assert.Equal("ProcessResult", fact.Kind); Assert.Equal(task.PublicId, fact.SourceId);
        Assert.DoesNotContain("Motivo privado", fact.Summary);
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), x => x.SourceType == "Model" && x.Kind == "ProcessResult");
    }
}
