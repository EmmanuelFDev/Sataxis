using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AdministrativeClosureSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ClosureKeepsHistoricalErrorsAttemptsCheckpointsAndNoticesAcrossFamilies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "closure-admin" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(actor, role); await db.SaveChangesAsync();
        db.AddInitialRoleGrants(role);
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new Actor(actor.PublicId), PartialUpdateSqlFixture.Audit(db));
        foreach (var kind in new[] { nameof(Person), nameof(Account), nameof(OrganizationUnit), nameof(Position),
                     nameof(AgileRole), nameof(TechnicalRole), nameof(BusinessApplication), nameof(Connector), nameof(SoDRule), "ReportExport" })
        {
            var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = kind, EntityId = 100, EntitySequence = 1, Status = ExecutionQueueStatuses.Completed,
                FinishedAt = DateTimeOffset.UtcNow, ResultJson = "{\"modelApplied\":true}" };
            db.Add(root); await db.SaveChangesAsync();
            var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
                EntityType = kind, ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed,
                Attempts = 59023, MaxAttempts = 59023, ErrorMessage = "Fallo histórico de cierre",
                FinishedAt = DateTimeOffset.UtcNow, ResultJson = "{\"workerCompletionCheckpoint\":{\"outcome\":\"WaitingForAccountApplication\"}}" };
            db.Add(child); await db.SaveChangesAsync();
            var errorResult = child.ResultJson;
            var errorFinishedAt = child.FinishedAt;
            db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog { ExecutionQueueItemId = child.Id, Level = "Error", Message = "Evidencia previa", DetailsJson = "{\"attempt\":59023}" });
            await db.SaveChangesAsync();
            var original = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id], false, default)).Single();
            var presentation = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id], false, default, summaryOnly: true)).Single();
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(original.Summary), System.Text.Json.JsonSerializer.Serialize(presentation.Summary));
            Assert.StartsWith("S2:", original.AdministrativeClosureScopeVersion);
            var noticesBefore = await db.NotificationOccurrences.AsNoTracking().OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.Title, x.Summary, x.Severity }).ToArrayAsync();
            var dto = await queue.GetAsync(root.PublicId);
            if (kind == nameof(SoDRule))
            {
                Assert.Null(dto);
                continue;
            }
            Assert.NotNull(dto);
            Assert.True(dto.ActionCapabilities!.CanRecoverOperability.Allowed);
            Assert.False(dto.ActionCapabilities.CanCloseAdministrative.Visible);
            var result = (await queue.CloseAdministrativeAsync(root.PublicId,
                new(dto.RowVersion, dto.AdministrativeClosureScopeVersion, "Seguimiento histórico revisado", true)))!;
            Assert.NotNull(result.AdministrativeClosure);
            Assert.Equal(actor.PublicId, result.AdministrativeClosure!.ClosedBySysUserId);
            db.ChangeTracker.Clear();
            var closedChild = await db.ExecutionQueueItems.SingleAsync(x => x.Id == child.Id);
            Assert.Equal(ExecutionQueueStatuses.Failed, closedChild.Status);
            Assert.Equal(59023, closedChild.Attempts); Assert.Equal(59023, closedChild.MaxAttempts);
            Assert.Equal(errorFinishedAt, closedChild.FinishedAt); Assert.Equal(child.ErrorMessage, closedChild.ErrorMessage);
            Assert.Contains("WaitingForAccountApplication", closedChild.ResultJson);
            Assert.Equal(errorResult, System.Text.Json.JsonDocument.Parse((await db.ExecutionQueueItemLogs
                .SingleAsync(x => x.ExecutionQueueItemId == child.Id && x.Level == "Information")).DetailsJson)
                .RootElement.GetProperty("ResultBeforeClosure").GetString());
            Assert.True(await db.ExecutionQueueItemLogs.AnyAsync(x => x.ExecutionQueueItemId == child.Id && x.Message == "Evidencia previa"));
            Assert.False(await db.AccessRemediationTasks.AnyAsync());
            Assert.Equal(noticesBefore, await db.NotificationOccurrences.AsNoTracking().OrderBy(x => x.Id)
                .Select(x => new { x.Id, x.Title, x.Summary, x.Severity }).ToArrayAsync());
            var closed = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id, child.Id], false, default));
            var closedPresentation = await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id, child.Id], false, default, summaryOnly: true);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(closed.Select(item => item.Summary)),
                System.Text.Json.JsonSerializer.Serialize(closedPresentation.Select(item => item.Summary)));
            Assert.All(closed, x => Assert.False(GovernedOperationSummaryFactory.ShouldExpose(x.Summary)));
            Assert.Equal(original.ResultVersion, closed.Single(x => x.Task.Id == root.Id).ResultVersion);
            Assert.Equal(ExecutionQueueStatuses.Failed, closed.Single(x => x.Task.Id == root.Id).NotificationOutcome);
            Assert.False(result.ActionCapabilities!.CanCloseAdministrative.Visible);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ClosureChecksDescendantConcurrencyAndReopensOnlyWhenScopeChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "closure-concurrency" }; var role = new SysRole { Code = SysRoleCodes.IamAdministrator };
        db.AddRange(actor, role);
        await db.SaveChangesAsync();
        db.AddInitialRoleGrants(role);
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        var root = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = 100, EntitySequence = 1,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed };
        db.Add(root); await db.SaveChangesAsync();
        var failed = new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed, Attempts = 1 };
        db.Add(failed); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new Actor(actor.PublicId));
        var dto = (await queue.GetAsync(root.PublicId))!;
        var request = new CloseAdministrativeRequest(dto.RowVersion, dto.AdministrativeClosureScopeVersion, "Resultado revisado", true);
        await using (var other = fixture.CreateContext()) await other.ExecutionQueueItems.Where(x => x.Id == failed.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.Attempts, 2));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => queue.CloseAdministrativeAsync(root.PublicId, request));
        db.ChangeTracker.Clear(); dto = (await queue.GetAsync(root.PublicId))!;
        await queue.CloseAdministrativeAsync(root.PublicId, request with { ScopeVersion = dto.AdministrativeClosureScopeVersion });
        db.ChangeTracker.Clear();
        Assert.NotNull((await queue.GetAsync(root.PublicId))!.AdministrativeClosure);
        await using (var other = fixture.CreateContext())
        {
            var row = await other.ExecutionQueueItems.SingleAsync(x => x.Id == failed.Id);
            row.Status = ExecutionQueueStatuses.Retry; await other.SaveChangesAsync();
        }
        db.ChangeTracker.Clear();
        var reopened = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id], false, default)).Single();
        Assert.Null(reopened.Summary.AdministrativeClosure);
        Assert.True(GovernedOperationSummaryFactory.ShouldExpose(reopened.Summary));
        await using (var other = fixture.CreateContext())
            await other.ExecutionQueueItems.Where(x => x.Id == failed.Id).ExecuteUpdateAsync(x => x.SetProperty(i => i.Status, ExecutionQueueStatuses.Failed));
        db.ChangeTracker.Clear();
        // Un nuevo fallo después del reintento, aunque tenga el mismo estado final, conserva otra versión.
        await using (var other = fixture.CreateContext())
            await other.ExecutionQueueItems.Where(x => x.Id == failed.Id).ExecuteUpdateAsync(x => x.SetProperty(i => i.Attempts, 3));
        Assert.Null((await queue.GetAsync(root.PublicId))!.AdministrativeClosure);
        Assert.Contains("administrativeClosures", (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == root.Id)).ResultJson);
    }

    [LiveSqlServerTheory, InlineData("Running"), InlineData("Queued"), InlineData("Paused"), InlineData("Scheduled"),
     InlineData("physical"), InlineData("model"), InlineData("modelWithoutSequence"), InlineData("permission"), InlineData("reason"), InlineData("acknowledgment"), InlineData("version"), Trait("Category", "LiveConnector")]
    public async Task ClosureRejectsUnsafeOrUnauthorizedRequestsWithoutChangingEvidence(string condition)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "closure-guard" };
        var role = new SysRole { Code = condition == "permission" ? SysRoleCodes.ReadOnlyUser : SysRoleCodes.IamAdministrator };
        db.AddRange(actor, role);
        await db.SaveChangesAsync();
        db.AddInitialRoleGrants(role);
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        var root = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Failed,
            JobType = condition == "modelWithoutSequence" ? ExecutionQueueTypes.RoleModelApplication : "",
            EntitySequence = condition == "model" ? 1 : null, ResultJson = "{\"error\":\"original\"}", Attempts = 2 };
        db.Add(root); await db.SaveChangesAsync();
        if (condition is "Running" or "Queued" or "Paused" or "Scheduled")
            db.Add(new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id, Status = condition });
        if (condition == "physical") db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = root.Id, ResourceKey = "accounttechnicalconnection:100" });
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new Actor(actor.PublicId, condition == "permission"));
        var dto = (await queue.GetAsync(root.PublicId))!;
        var request = new CloseAdministrativeRequest(condition == "version" ? "AQ==" : dto.RowVersion, dto.AdministrativeClosureScopeVersion,
            condition == "reason" ? " " : "Resultado revisado", condition != "acknowledgment");
        if (condition == "permission") await Assert.ThrowsAsync<UnauthorizedAccessException>(() => queue.CloseAdministrativeAsync(root.PublicId, request));
        else if (condition == "version") await Assert.ThrowsAsync<ResourceVersionConflictException>(() => queue.CloseAdministrativeAsync(root.PublicId, request));
        else await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CloseAdministrativeAsync(root.PublicId, request));
        db.ChangeTracker.Clear();
        var unchanged = await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id);
        Assert.Equal("{\"error\":\"original\"}", unchanged.ResultJson); Assert.Equal(2, unchanged.Attempts);
        Assert.False(await db.ExecutionQueueItemLogs.AnyAsync());
    }

    [LiveSqlServerTheory, InlineData("Verified", true), InlineData("VerificationPending", false),
     InlineData("Failed", false), InlineData("FailedSafe", true), Trait("Category", "LiveConnector")]
    public async Task ClosureKeepsCompletedAccessesAndRejectsPendingVerificationOrUncertainEffects(string state, bool allowed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "closure-access" }; var role = new SysRole { Code = SysRoleCodes.IamAdministrator };
        db.AddRange(actor, role);
        await db.SaveChangesAsync();
        db.AddInitialRoleGrants(role);
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        var root = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Completed };
        var task = new AccessRemediationTask { Status = state == "FailedSafe" ? AccessRemediationStatuses.Failed : state };
        db.AddRange(root, task); await db.SaveChangesAsync();
        var physical = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, ParentExecutionQueueItemId = root.Id,
            Status = state.StartsWith("Failed") ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed,
            Attempts = 1, ResultJson = state == "FailedSafe" ? "{\"externalMutationStarted\":false}" : "{}" };
        db.AddRange(physical, new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed });
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new Actor(actor.PublicId)); var dto = (await queue.GetAsync(root.PublicId))!;
        var request = new CloseAdministrativeRequest(dto.RowVersion, dto.AdministrativeClosureScopeVersion, "Incidente revisado", true);
        if (allowed) Assert.NotNull((await queue.CloseAdministrativeAsync(root.PublicId, request))!.AdministrativeClosure);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CloseAdministrativeAsync(root.PublicId, request));
        db.ChangeTracker.Clear();
        Assert.Equal(1, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == physical.Id)).Attempts);
        Assert.Equal(task.Status, (await db.AccessRemediationTasks.SingleAsync()).Status);
    }

    private sealed record Actor(Guid Id, bool ReadOnly = false) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => Id; public string Username => "closure-admin";
        public IReadOnlyList<string> Roles => ReadOnly ? [SysRoleCodes.ReadOnlyUser] : [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Pruebas de cierre administrativo";
        public string CorrelationId => "administrative-closure"; public string RequestPath => ""; public string HttpMethod => "";
    }
}
