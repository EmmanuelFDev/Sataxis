using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task LaborRoleStateFactsUseOneOrTwoMilestonesAccordingToTheirActualPopulation(bool activating, bool impact)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        (await db.LaborRoles.SingleAsync(role => role.Id == seed.Roles[0].Id)).Status = activating ? "Inactive" : "Active";
        await db.SaveChangesAsync(); if (impact) await AssignAsync(db, seed, 2);
        var models = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, actor), new AccessImpactPopulationQuery(db), null!);
        var before = (await models.GetAsync(seed.Roles[0].PublicId))!;
        await models.SaveAsync(before.Id, PutLaborRoleModelRequest.From(before).ToSaveRequest() with
            { Status = activating ? "Active" : "Inactive", Reason = "Cambio de estado del Rol" });
        var root = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, root);
        var definition = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        var application = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        await application.ApplyLaborRoleModelChangeByInternalIdAsync(seed.Roles[0].Id, definition, root.Id);
        await application.ApplyLaborRoleModelChangeByInternalIdAsync(seed.Roles[0].Id, definition, root.Id);
        Assert.Equal(activating ? "Active" : "Inactive", (await db.LaborRoles.SingleAsync(role => role.Id == seed.Roles[0].Id)).Status);
        var initial = await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync();
        if (impact) Assert.Equal("ProcessStarted", Assert.Single(initial).Kind);
        else Assert.Empty(initial);
        ExecutionQueueItem? child = null;
        if (impact)
        {
            child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person),
                EntityId = seed.People[2].Id, ParentExecutionQueueItemId = root.Id, Status = "Queued" };
            db.Add(child); await db.SaveChangesAsync(); await RunAsync(db, child);
        }
        var queue = new ExecutionQueueService(db);
        await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-posicion", new(true));
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
        if (child is not null) await queue.CompleteOwnedByInternalIdAsync(child.Id, "worker-posicion", new(true));
        var facts = await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(impact ? 2 : 1, facts.Length);
        var copies = await db.UserNotifications.Include(copy => copy.Occurrence).Where(copy => copy.Occurrence.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(facts.Length, copies.Length); Assert.All(copies, copy => Assert.Equal(actors.Requester.Id, copy.RecipientSysUserId));
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceId == root.PublicId && notice.Kind == "ProcessResult" && notice.SourceType != "Catalog"));
    }
}
