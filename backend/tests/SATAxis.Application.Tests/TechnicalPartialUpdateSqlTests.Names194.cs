using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DeviationReviewNames194DistinguishFirstReviewAndReassignmentWithTheSameParticipants()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var deviation = new AccessDeviation { DeviationNumber = "DESV-NAMES194", Status = AccessDeviationStatuses.InReview,
            AssignedSysUserId = actors.Owner.Id };
        db.Add(deviation); await db.SaveChangesAsync();
        await DeviationDecisionNotice.CaptureAsync(db, deviation, null, default);
        deviation.AssignedSysUserId = actors.Requester.Id; await db.SaveChangesAsync();
        await DeviationDecisionNotice.CaptureAsync(db, deviation, null, default, previousAssignee: actors.Owner.Id);
        var notices = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(new[] { "Desvío de Acceso enviado a revisión: DESV-NAMES194", "Revisión de Desvío de Acceso reasignada: DESV-NAMES194" }, notices.Select(x => x.Title));
        foreach (var notice in notices)
            Assert.Equal(new[] { actors.Owner.Id, actors.Requester.Id }.Order(), await db.UserNotifications
                .Where(x => x.NotificationOccurrenceId == notice.Id).OrderBy(x => x.RecipientSysUserId).Select(x => x.RecipientSysUserId).ToArrayAsync());
        Assert.Equal(4, await db.UserNotifications.CountAsync()); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
