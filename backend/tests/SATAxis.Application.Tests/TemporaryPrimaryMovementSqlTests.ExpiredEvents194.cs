using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExpiredUnappliedMovementEvent194ExplainsItsOnlyOutcomeWithoutInventingAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var users = await AddNoticeRecipientsAsync(db, source.PersonId); var clock = new MovementClock(DateTimeOffset.UtcNow);
        var start = clock.Now.AddHours(1);
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).MoveAsync(source.PublicId,
            new(seed.Target, start, true, start.AddMinutes(5), Convert.ToBase64String(source.RowVersion), Reason: "Traslado privado de prueba"))).Status);
        var queueId = await RunningAsync(db, ExecutionOperationTypes.Move);
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId); root.RequestedBySysUserId = users[0].Id; await db.SaveChangesAsync();
        clock.Now = start.AddMinutes(6);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(queueId, new(true));
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId && x.Kind == OrganizationalNoticeContext.Kind).ToArrayAsync());
        Assert.StartsWith("Traslado no aplicado por período vencido", fact.Title); Assert.Equal("Information", fact.Severity);
        Assert.DoesNotContain("privado", fact.Summary);
        Assert.Equal(users.Select(x => x.Id).OrderBy(x => x), await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id)
            .Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
        Assert.Null((await db.PersonOrganizationalAssignments.SingleAsync()).ValidTo);
        Assert.Empty(await db.PersonOrganizationalMovements.ToArrayAsync()); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessStarted" || x.Kind == "ProcessAttention").ToArrayAsync());
    }
}
