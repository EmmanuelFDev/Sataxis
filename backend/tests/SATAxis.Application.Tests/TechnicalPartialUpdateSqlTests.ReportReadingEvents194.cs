using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReportReadingEvents194KeepPreviewFiltersSortingAndPagesSilent()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        setup.AddRange(new AuditLog { Username = actors.Requester.Username, SysUserPublicId = actors.Requester.PublicId, Action = "Login", Module = "AUT", Result = "Success" },
            new AuditLog { Username = actors.Requester.Username, SysUserPublicId = actors.Requester.PublicId, Action = "Login", Module = "AUT", Result = "Success" },
            new AuditLog { Username = actors.Owner.Username, SysUserPublicId = actors.Owner.PublicId, Action = "Login", Module = "AUT", Result = "Success" });
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var service = new ReportService(db);
        var first = await service.QueryAsync(new("AUD_LOGIN", PageSize: 1, SortBy: "usuario", SortDir: "asc"));
        var next = await service.QueryAsync(new("AUD_LOGIN", Page: 2, PageSize: 1, SortBy: "usuario", SortDir: "desc"));
        Assert.Equal(3, first.Total); Assert.Equal(3, next.Total); Assert.Single(first.Items); Assert.Single(next.Items);
        var filtered = await service.QueryAsync(new("AUD_LOGIN", FiltersJson: JsonSerializer.Serialize(new {
            usuario = actors.Requester.Username, selectedColumns = "usuario" }), SortBy: "usuario", SortDir: "asc"));
        Assert.Equal(2, filtered.Total);
        Assert.All(filtered.Items, row => Assert.StartsWith(actors.Requester.Username, row["usuario"]));
        Assert.Empty(await db.ReportRuns.ToArrayAsync()); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync()); Assert.Empty(await db.UserNotifications.ToArrayAsync());
    }
}
