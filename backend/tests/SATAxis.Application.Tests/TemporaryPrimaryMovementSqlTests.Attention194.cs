using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OrganizationalFailedFinalDoesNotRepeatForEvidenceAndKeepsItsPersonalHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var users = await AddNoticeRecipientsAsync(db, assignment.PersonId);
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(PersonOrganizationalAssignment),
            EntityId = assignment.Id, Status = "Running", RequestedBySysUserId = users[0].Id };
        db.Add(root); await db.SaveChangesAsync();
        await OrganizationalNoticeService.CaptureAsync(db, root, "Assignment", assignment.Id, assignment.ValidFrom, default); await db.SaveChangesAsync();
        var failed = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person),
            EntityId = assignment.PersonId, ParentExecutionQueueItemId = root.Id, Status = "Failed", FinishedAt = DateTimeOffset.UtcNow };
        var pending = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person),
            EntityId = assignment.PersonId, ParentExecutionQueueItemId = root.Id, Status = "Queued" };
        db.AddRange(failed, pending); root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.EventKey.Contains(":attention:") || notice.EventKey.Contains(":result:")));
        pending.Status = "Completed"; pending.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var final = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == OrganizationalNoticeContext.Kind
            && notice.EventKey.Contains(":result:")).ToArrayAsync());
        Assert.Equal("Error", final.Severity);
        var personal = await db.UserNotifications.SingleAsync(copy => copy.NotificationOccurrenceId == final.Id && copy.RecipientSysUserId == users[0].Id);
        personal.IsRead = true; personal.ReadAt = DateTimeOffset.UtcNow; personal.IsArchived = true; await db.SaveChangesAsync();
        for (var poll = 0; poll < 3; poll++)
        { failed.FinishedAt = DateTimeOffset.UtcNow; failed.ErrorMessage = "Evidencia técnica " + poll; await db.SaveChangesAsync(); }
        var later = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person),
            EntityId = assignment.PersonId, ParentExecutionQueueItemId = root.Id, Status = "Failed", FinishedAt = DateTimeOffset.UtcNow };
        db.Add(later); await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == OrganizationalNoticeContext.Kind && notice.EventKey.Contains(":result:")).ToArrayAsync());
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.EventKey.Contains(":attention:")));
        Assert.True(personal.IsRead); Assert.True(personal.IsArchived);
    }
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OrganizationalSchedulingSingleFinal194KeepsItsClosureFailureSeparateFromFutureLegs()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var users = await AddNoticeRecipientsAsync(db, source.PersonId);
        var service = Service(db);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.MoveAsync(source.PublicId,
            new(seed.Target, DateTimeOffset.UtcNow.AddDays(1), false, null, Convert.ToBase64String(source.RowVersion), "Motivo de prueba"))).Status);
        var rootId = await RunningAsync(db, ExecutionOperationTypes.Move);
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.Id == rootId); root.RequestedBySysUserId = users[0].Id;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyMovementByInternalIdAsync(source.Id, root.Id)).Status);
        root.Status = ExecutionQueueStatuses.Failed; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var final = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId && x.EventKey.Contains(":result:")).ToArrayAsync());
        Assert.Equal("Error", final.Severity); Assert.StartsWith("Cambio organizativo aplicado", final.Title);
        Assert.Equal(5, await db.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == final.Id));
        root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId && x.EventKey.Contains(":result:")).ToArrayAsync());
        Assert.True(await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == root.Id && x.Status == "Scheduled"));
    }

}
