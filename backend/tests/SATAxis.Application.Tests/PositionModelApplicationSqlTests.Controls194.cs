using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualControlBeforeApplicationKeepsItsOwnHistoryAndSafeBasicDetail()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(actors.Requester));
        var root = await ProposeAsync(db, seed, new Actor(actors.Requester));
        root.Status = "Queued"; root.LockedByWorkerName = ""; root.LockedUntil = null; await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        Assert.Equal("Paused", (await queue.PauseAsync(root.PublicId, "Motivo privado de control"))!.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.PauseAsync(root.PublicId, "Repetición"));
        Assert.Equal("Queued", (await queue.ResumeAsync(root.PublicId, "Motivo privado de control"))!.Status);
        var facts = await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessControl").OrderBy(notice => notice.Id).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.All(facts, fact => Assert.Equal("Model", fact.SourceType));
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        var original = await db.UserNotifications.Include(copy => copy.Occurrence)
            .FirstAsync(copy => copy.Occurrence.Kind == "ProcessControl");
        original.IsRead = true; original.ReadAt = DateTimeOffset.UtcNow; original.IsArchived = true; await db.SaveChangesAsync();
        await queue.PauseAsync(root.PublicId, "Segundo ciclo"); await queue.ResumeAsync(root.PublicId, "Segundo ciclo");
        Assert.Equal(4, await db.NotificationOccurrences.CountAsync(notice => notice.Kind == "ProcessControl"));
        Assert.True(original.IsRead); Assert.True(original.IsArchived);
        db.SysUserRoles.RemoveRange(await db.SysUserRoles.Where(role => role.SysUserId == actors.Requester.Id).ToArrayAsync()); await db.SaveChangesAsync();
        var center = new UserNotificationCenterService(db, new Actor(actors.Requester));
        var detail = (await center.DetailAsync(original.PublicId, default))!;
        Assert.NotNull(detail); Assert.Equal("Paused", detail.Notification.State!.Code);
        Assert.Null(detail.Context); Assert.Empty(detail.Resources ?? []); Assert.False(detail.CanOpenOrigin);
        Assert.DoesNotContain("Motivo privado", detail.Notification.Summary);
        Assert.Equal(4, (await center.SummaryAsync(default)).TotalCount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RunningPauseNotifiesOnlyWhenAcknowledgedAndAnEarlyWithdrawalDoesNotInventControls()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var scope = await AppliedControlScopeAsync(fixture);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(scope.Requester));
        var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
        var child = scope.Children[0];
        var other = await db.ExecutionQueueItems.SingleAsync(item => item.Id == scope.Children[1].Id);
        other.Status = "Completed"; other.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        await queue.PauseGlobalAsync("Pausa solicitada");
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessControl"));
        await queue.ResumeGlobalAsync("Retirar petición antes de detenerse");
        await queue.CompleteOwnedByInternalIdAsync(child.Id, "worker-posicion", new(false, ErrorCode: "EXECUTION_CONTROL_REQUESTED"));
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessControl"));
        db.ChangeTracker.Clear(); var running = await db.ExecutionQueueItems.SingleAsync(item => item.Id == child.Id);
        await RunAsync(db, running);
        await queue.PauseAsync(child.PublicId, "Nueva pausa");
        await queue.CompleteOwnedByInternalIdAsync(child.Id, "worker-posicion", new(false, ErrorCode: "EXECUTION_CONTROL_REQUESTED"));
        var pause = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessControl").ToArrayAsync());
        Assert.Equal("Catalog", pause.SourceType); Assert.Equal(scope.Root.PublicId, pause.SourceId);
        Assert.Contains(":control:pause:", pause.EventKey);
        var copies = await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == pause.Id).ToArrayAsync();
        Assert.Equal(new[] { scope.Requester.Id, scope.Owner.Id }.Order(), copies.Select(copy => copy.RecipientSysUserId).Order());
        Assert.Contains("Responsable de Posición", copies.Single(copy => copy.RecipientSysUserId == scope.Owner.Id).ReceiptReason);
        await queue.ResumeAsync(child.PublicId, "Continuar");
        Assert.Equal(2, await db.NotificationOccurrences.CountAsync(notice => notice.Kind == "ProcessControl"));
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessStarted").ToArrayAsync());
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog" && notice.Kind == "ProcessResult"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GlobalControlHasOneFactPerBusinessChangeEvenAfterLateAcknowledgmentAndRetention()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var scope = await AppliedControlScopeAsync(fixture);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(scope.Requester));
        // El cambio conserva la audiencia capturada; no releer fichas desde la pausa.
        (await db.Positions.SingleAsync()).ResponsiblePersonId = null; await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
        await queue.PauseGlobalAsync("Pausa privada global");
        var pause = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessControl").ToArrayAsync());
        Assert.Equal(2, await db.UserNotifications.CountAsync(copy => copy.NotificationOccurrenceId == pause.Id));
        Assert.DoesNotContain("Pausa privada", pause.Summary);
        foreach (var copy in await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == pause.Id).ToArrayAsync())
        { copy.IsRead = true; copy.ReadAt = DateTimeOffset.UtcNow.AddDays(-200); }
        pause.OccurredAt = DateTimeOffset.UtcNow.AddDays(-200); await db.SaveChangesAsync();
        Assert.Equal(2, await new NotificationRetentionService(db).PurgeAsync(default));
        db.ChangeTracker.Clear();
        await queue.CompleteOwnedByInternalIdAsync(scope.Children[0].Id, "worker-posicion", new(false, ErrorCode: "EXECUTION_CONTROL_REQUESTED"));
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessControl").ToArrayAsync());
        Assert.False(await db.UserNotifications.AnyAsync(copy => copy.NotificationOccurrenceId == pause.Id));
        await queue.ResumeGlobalAsync("Reanudación privada global");
        Assert.Equal(2, await db.NotificationOccurrences.CountAsync(notice => notice.Kind == "ProcessControl"));
        Assert.Equal(2, await db.UserNotifications.Include(copy => copy.Occurrence).CountAsync(copy => copy.Occurrence.Kind == "ProcessControl"));
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessStarted").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GlobalControlAuditRollbackDoesNotLeaveRequestsFactsOrPausedWork()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var scope = await AppliedControlScopeAsync(fixture);
        await using (var db = new SataxisDbContext(fixture.Options, new Actor(scope.Requester)))
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ExecutionQueueService(db, audit: new FailingAudit()).PauseGlobalAsync("Fallo esperado"));
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessControl" || notice.SourceType == "WorkerControl"));
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(item => item.PauseRequested || item.Status == "Paused"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AutomaticWaitAndRecoveryDoNotPublishManualControlFacts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var scope = await AppliedControlScopeAsync(fixture);
        await using var db = fixture.CreateContext(); var child = await db.ExecutionQueueItems.SingleAsync(item => item.Id == scope.Children[1].Id);
        child.Status = "Paused"; child.WaitingReasonCode = "WaitingApproval"; await db.SaveChangesAsync();
        child.Status = "Queued"; child.WaitingReasonCode = ""; await db.SaveChangesAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessControl" || notice.SourceType == "WorkerControl"));
    }

    private static async Task<(ExecutionQueueItem Root, ExecutionQueueItem[] Children, SysUser Requester, SysUser Owner)> AppliedControlScopeAsync(PartialUpdateSqlFixture fixture)
    {
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(actors.Requester));
        (await db.SysUsers.SingleAsync(user => user.Id == actors.Approver.Id)).PersonId = seed.People[1].Id;
        (await db.Positions.SingleAsync()).ResponsiblePersonId = seed.People[1].Id;
        await AssignAsync(db, seed, 0); await AssignAsync(db, seed, 2);
        var root = await ProposeAsync(db, seed, new Actor(actors.Requester));
        await Models(db, new Actor(actors.Requester)).ApplyProposedModelByInternalTaskIdAsync(root.Id);
        var children = new[] { seed.People[0], seed.People[2] }.Select(person => new ExecutionQueueItem
        { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person), EntityId = person.Id,
            ParentExecutionQueueItemId = root.Id, Status = "Queued" }).ToArray();
        db.AddRange(children); await db.SaveChangesAsync(); await RunAsync(db, children[0]);
        var continuation = DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, TemporaryPrimaryMovementSqlTests.LateRecipientContinuation>();
        ((TemporaryPrimaryMovementSqlTests.LateRecipientContinuation)continuation).Reevaluate = () => Task.CompletedTask;
        await new ExecutionQueueService(db, recipientAccess: () => continuation).CompleteOwnedByInternalIdAsync(root.Id, "worker-posicion", new(true));
        return (root, children, actors.Requester, actors.Approver);
    }
}
