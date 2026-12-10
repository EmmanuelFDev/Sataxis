using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AppliedBriefChangeWaitsForItsOwnedClosureAndKeepsOneFailedFinal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var root = await ProposeAsync(db, seed, actor);
        await Models(db, actor).ApplyProposedModelByInternalTaskIdAsync(root.Id);
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessResult"));
        var appliedVersion = (await db.Positions.AsNoTracking().SingleAsync()).RowVersion;
        var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
        await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-posicion", new(false, ErrorMessage: "Cierre técnico privado"));
        var final = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal("Error", final.Severity); Assert.Contains("El cambio se aplicó", final.Summary);
        Assert.Contains(": operación finalizada con errores", final.Title);
        Assert.DoesNotContain("revisión de accesos", final.Title);
        Assert.DoesNotContain("Cierre técnico privado", final.Summary);
        var personal = Assert.Single(await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == final.Id).ToArrayAsync());
        personal.IsRead = true; personal.ReadAt = DateTimeOffset.UtcNow; personal.IsArchived = true; await db.SaveChangesAsync();
        await queue.RetryAsync(root.PublicId, "Reintentar solamente el cierre");
        await queue.PauseAsync(root.PublicId, "Pausar el cierre"); await queue.ResumeAsync(root.PublicId, "Continuar el cierre");
        var controls = await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessControl" && notice.SourceId == root.PublicId).ToArrayAsync();
        Assert.Equal(2, controls.Length);
        foreach (var control in controls)
            Assert.Equal(actors.Requester.Id, Assert.Single(await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == control.Id).ToArrayAsync()).RecipientSysUserId);
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessResult").ToArrayAsync());
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessStarted" || notice.Kind == "ProcessAttention"));
        Assert.Equal(appliedVersion, (await db.Positions.AsNoTracking().SingleAsync()).RowVersion);
        Assert.True(personal.IsRead); Assert.True(personal.IsArchived);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedCatalogProposalHasOneFailedFinalWithoutInventingApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var root = await ProposeAsync(db, seed, actor);
        var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
        await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-posicion", new(false, ErrorMessage: "Diagnóstico privado"));
        var final = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal("Error", final.Severity); Assert.Equal(root.PublicId, final.SourceId);
        Assert.Contains("sin una aplicación completa confirmada", final.Summary);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        var copy = Assert.Single(await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == final.Id).ToArrayAsync());
        copy.IsRead = true; copy.ReadAt = DateTimeOffset.UtcNow; copy.IsArchived = true; await db.SaveChangesAsync();
        var tracked = await db.ExecutionQueueItems.SingleAsync(); tracked.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessResult").ToArrayAsync());
        db.SysUserRoles.RemoveRange(await db.SysUserRoles.Where(role => role.SysUserId == actors.Requester.Id).ToArrayAsync()); await db.SaveChangesAsync();
        var detail = (await new UserNotificationCenterService(db, actor).DetailAsync(copy.PublicId, default))!;
        Assert.NotNull(detail); Assert.Equal("Failed", detail.Notification.State!.Code);
        Assert.Null(detail.Context); Assert.Empty(detail.Resources ?? []); Assert.False(detail.CanOpenOrigin);
        Assert.DoesNotContain("Diagnóstico privado", detail.Notification.Summary);
        Assert.True(copy.IsRead); Assert.True(copy.IsArchived);
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessStarted" || notice.Kind == "ProcessAttention"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentFormalConsequencesPublishOnlyOneFinalFact()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var scope = await AppliedControlScopeAsync(fixture);
        await using (var db = fixture.CreateContext()) await RunAsync(db, await db.ExecutionQueueItems.SingleAsync(item => item.Id == scope.Children[1].Id));
        async Task Complete(long id)
        {
            await using var db = fixture.CreateContext();
            var continuation = System.Reflection.DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, TemporaryPrimaryMovementSqlTests.LateRecipientContinuation>();
            ((TemporaryPrimaryMovementSqlTests.LateRecipientContinuation)continuation).Reevaluate = () => Task.CompletedTask;
            await new ExecutionQueueService(db, recipientAccess: () => continuation).CompleteOwnedByInternalIdAsync(id, "worker-posicion", new(true));
        }
        await Task.WhenAll(scope.Children.Select(child => Complete(child.Id)));
        await using var verify = fixture.CreateContext();
        var final = await verify.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog" && notice.Kind == "ProcessResult").ToArrayAsync();
        Assert.True(final.Length == 1, System.Text.Json.JsonSerializer.Serialize(new
        { Scope = await OrganizationalNoticeService.ReadBusinessScopeAsync(verify, await verify.ExecutionQueueItems.SingleAsync(item => item.Id == scope.Root.Id), scope.Children.Select(child => child.EntityId!.Value).ToArray(), default),
            Work = await verify.ExecutionQueueItems.Select(item => new { item.PublicId, item.Status, item.FinishedAt }).ToArrayAsync() }));
        Assert.Single(await verify.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog" && notice.Kind == "ProcessStarted").ToArrayAsync());
        Assert.Equal(2, await verify.UserNotifications.Include(copy => copy.Occurrence).CountAsync(copy => copy.Occurrence.SourceType == "Catalog" && copy.Occurrence.Kind == "ProcessResult"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FormalFailuresWaitForEveryChildAndKeepOneFinalAcrossLaterFailures()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var scope = await AppliedControlScopeAsync(fixture);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(scope.Requester));
        var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
        await queue.CompleteOwnedByInternalIdAsync(scope.Children[0].Id, "worker-posicion", new(false, ErrorMessage: "Detalle técnico privado"));
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessAttention" || notice.Kind == "ProcessResult"));
        await RunAsync(db, await db.ExecutionQueueItems.SingleAsync(x => x.Id == scope.Children[1].Id));
        await queue.CompleteOwnedByInternalIdAsync(scope.Children[1].Id, "worker-posicion", new(false, ErrorMessage: "Otro fallo privado"));
        var final = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal("Error", final.Severity);
        var copies = await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == final.Id).ToArrayAsync();
        Assert.Equal(2, copies.Length);
        var personal = copies.Single(copy => copy.RecipientSysUserId == scope.Owner.Id);
        personal.IsRead = true; personal.ReadAt = DateTimeOffset.UtcNow; personal.IsArchived = true; await db.SaveChangesAsync();
        var failed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == scope.Children[0].Id);
        for (var poll = 0; poll < 3; poll++)
        { failed.FinishedAt = DateTimeOffset.UtcNow; failed.ErrorMessage = "Evidencia enriquecida " + poll; await db.SaveChangesAsync(); }
        await queue.RetryAsync(failed.PublicId, "Reintento explícito");
        Assert.Equal(failed.PublicId, (await queue.ClaimNextAsync("worker-posicion", TimeSpan.FromMinutes(10)))!.PublicId);
        await queue.CompleteOwnedByInternalIdAsync(failed.Id, "worker-posicion", new(false, ErrorMessage: "Nuevo fallo privado"));
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessResult").ToArrayAsync());
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.Kind == "ProcessStarted").ToArrayAsync());
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessAttention"));
        Assert.True(personal.IsRead); Assert.True(personal.IsArchived);
    }
}
