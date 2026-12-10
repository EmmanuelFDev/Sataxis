using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class OperationalRecoveryFollowUpSqlTests
{
    [Fact]
    public void RecoveredFailedRootWithoutChildrenKeepsFollowUpOpenWithoutBlockingEdits()
    {
        var root = new ExecutionQueueItem { EntityType = nameof(Person), JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Failed, WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode };
        root.ResultJson = OperationalRecoveryMetadata.Record("{}", new(1, root.PublicId, Guid.NewGuid(), DateTimeOffset.UtcNow,
            "Continuar sin cerrar el seguimiento", root.Status, true));
        var summary = GovernedOperationSummaryFactory.Create(root, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        Assert.True(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.Equal("RequiresAttention", summary.PresentationState);
        Assert.False(summary.BlocksEntityOperations);
    }

    [LiveSqlServerTheory, InlineData(false, false), InlineData(true, false), InlineData(false, true), InlineData(true, true), Trait("Category", "LiveConnector")]
    public async Task HttpRecoveryOptionKeepsOrClosesFollowUpAndNeverRepeatsWork(bool close, bool hasUnstartedWork)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (actor, root, failed, unstarted, reservation) = await SeedAsync(db, hasUnstartedWork);
        await fixture.StartAsync<ExecutionQueueController>(sp => new(null!, null!,
            new ExecutionQueueService(sp.GetRequiredService<SataxisDbContext>(), actor,
                PartialUpdateSqlFixture.Audit(sp.GetRequiredService<SataxisDbContext>()))));
        fixture.Client.DefaultRequestHeaders.Add("X-Test-Role", SysRoleCodes.IamAdministrator);
        var before = (await fixture.Client.GetFromJsonAsync<QueueResponse>($"/api/executionqueue/{root.PublicId}"))!;
        Assert.True(before.ActionCapabilities!.CanRecoverOperability.Visible);
        Assert.False(before.ActionCapabilities.CanCloseAdministrative.Visible);
        var count = await db.ExecutionQueueItems.CountAsync();
        var notices = await db.NotificationOccurrences.CountAsync();
        var attempts = await db.ExecutionQueueItems.SumAsync(x => x.Attempts);
        var request = new RecoverOperabilityRequest(before.RowVersion, "Continuar con el resultado revisado", true)
        { CloseFollowUp = close, ScopeVersion = before.AdministrativeClosureScopeVersion };
        var response = await fixture.Client.PostAsJsonAsync($"/api/executionqueue/{root.PublicId}/recoveroperability", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<QueueResponse>())!;
        Assert.NotNull(result.OperationalRecovery);
        Assert.Equal(close, result.AdministrativeClosure is not null);
        Assert.False(result.ActionCapabilities!.CanRecoverOperability.Visible);
        Assert.Equal(!close, result.ActionCapabilities.CanCloseAdministrative.Visible);
        db.ChangeTracker.Clear();
        Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(attempts, await db.ExecutionQueueItems.SumAsync(x => x.Attempts));
        Assert.Equal(notices + (hasUnstartedWork ? 1 : 0), await db.NotificationOccurrences.CountAsync());
        var final = await db.NotificationOccurrences.SingleAsync(x => x.ExecutionId == root.PublicId);
        Assert.Equal("Error", final.Severity);
        var copies = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == final.Id).Select(x => x.RecipientSysUserId).ToArrayAsync();
        Assert.Single(copies);
        Assert.Equal(actor.Id, (await db.SysUsers.SingleAsync(x => x.Id == copies[0])).PublicId);
        var preserved = await db.ExecutionQueueItems.SingleAsync(x => x.Id == failed.Id);
        Assert.Equal(ExecutionQueueStatuses.Failed, preserved.Status); Assert.Equal(7, preserved.Attempts);
        Assert.Equal("Fallo revisado", preserved.ErrorMessage);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == unstarted.Id)).Status);
        Assert.True((await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(x => x.Id == reservation.Id)).IsDeleted);
        Assert.False(await db.AccessRemediationTasks.AnyAsync());
        var summary = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id], false, default)).Single().Summary;
        Assert.Equal(!close, GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.False(summary.BlocksEntityOperations);
        if (!close)
        {
            // La segunda decisión se ofrece después, usando el estado autoritativo nuevo.
            var later = await fixture.Client.PostAsJsonAsync($"/api/executionqueue/{root.PublicId}/closeadministrative",
                new CloseAdministrativeRequest(result.RowVersion, result.AdministrativeClosureScopeVersion, "Cerrar el seguimiento revisado", true));
            Assert.Equal(HttpStatusCode.OK, later.StatusCode);
            Assert.NotNull((await later.Content.ReadFromJsonAsync<QueueResponse>())!.AdministrativeClosure);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedFailureRollsBackRecoveryCancellationResourcesAuditAndNotices()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (actor, root, failed, unstarted, reservation) = await SeedAsync(db);
        db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = failed.Id, ResourceKey = "accounttechnicalconnection:100" });
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, actor, PartialUpdateSqlFixture.Audit(db));
        var dto = (await queue.GetAsync(root.PublicId))!;
        var originalResult = root.ResultJson;
        var notices = await db.NotificationOccurrences.CountAsync();
        var logs = await db.ExecutionQueueItemLogs.CountAsync(); var audits = await db.AuditLogs.CountAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RecoverOperabilityAsync(root.PublicId,
            new(dto.RowVersion, "Revisión conjunta", true) { CloseFollowUp = true, ScopeVersion = dto.AdministrativeClosureScopeVersion }));
        db.ChangeTracker.Clear();
        Assert.Equal(originalResult, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id)).ResultJson);
        Assert.Equal(ExecutionQueueStatuses.Queued, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == unstarted.Id)).Status);
        Assert.False((await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(x => x.Id == reservation.Id)).IsDeleted);
        Assert.Equal(logs, await db.ExecutionQueueItemLogs.CountAsync()); Assert.Equal(audits, await db.AuditLogs.CountAsync());
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
    }

    [LiveSqlServerTheory, InlineData("root"), InlineData("child"), InlineData("scope"), InlineData("permission"), InlineData("running"),
     Trait("Category", "LiveConnector")]
    public async Task CombinedDecisionRejectsChangedEvidenceMissingScopeAuthorityAndRunningWork(string condition)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (actor, root, failed, _, _) = await SeedAsync(db);
        var queue = new ExecutionQueueService(db, actor); var dto = (await queue.GetAsync(root.PublicId))!;
        if (condition is "root" or "child" or "running")
        {
            await using var other = fixture.CreateContext();
            if (condition == "root") await other.ExecutionQueueItems.Where(x => x.Id == root.Id).ExecuteUpdateAsync(x => x.SetProperty(i => i.ErrorMessage, "Otra revisión"));
            else if (condition == "child") await other.ExecutionQueueItems.Where(x => x.Id == failed.Id).ExecuteUpdateAsync(x => x.SetProperty(i => i.Attempts, 8));
            else await other.ExecutionQueueItems.Where(x => x.Id == failed.Id).ExecuteUpdateAsync(x => x.SetProperty(i => i.Status, ExecutionQueueStatuses.Running));
        }
        if (condition == "running") { db.ChangeTracker.Clear(); dto = (await queue.GetAsync(root.PublicId))!; }
        if (condition == "permission") queue = new ExecutionQueueService(db, actor with { ReadOnly = true });
        var request = new RecoverOperabilityRequest(dto.RowVersion, "Alcance revisado", true)
        { CloseFollowUp = true, ScopeVersion = condition == "scope" ? "" : dto.AdministrativeClosureScopeVersion };
        if (condition == "permission") await Assert.ThrowsAsync<UnauthorizedAccessException>(() => queue.RecoverOperabilityAsync(root.PublicId, request));
        else if (condition is "root" or "child") await Assert.ThrowsAsync<ResourceVersionConflictException>(() => queue.RecoverOperabilityAsync(root.PublicId, request));
        else await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RecoverOperabilityAsync(root.PublicId, request));
        db.ChangeTracker.Clear();
        Assert.False(OperationalRecoveryMetadata.IsRecovered((await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id)).ResultJson, root.PublicId));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedClosureKeepsEligibleRetryAndClosedResultsCannotBeRecoveredAgain()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (actor, root, failed, _, _) = await SeedAsync(db);
        var queue = new ExecutionQueueService(db, actor); var dto = (await queue.GetAsync(root.PublicId))!;
        var result = (await queue.RecoverOperabilityAsync(root.PublicId, new(dto.RowVersion, "Resultado revisado", true)
        { CloseFollowUp = true, ScopeVersion = dto.AdministrativeClosureScopeVersion }))!;
        var historical = (await queue.GetAsync(failed.PublicId))!;
        Assert.NotNull(historical.AdministrativeClosure); Assert.True(historical.ActionCapabilities!.CanRetry.Allowed);
        Assert.Equal(ExecutionQueueStatuses.Retry, (await queue.RetryAsync(failed.PublicId))!.Status);
        db.ChangeTracker.Clear(); Assert.Null((await queue.GetAsync(root.PublicId))!.AdministrativeClosure);

        // También impedir una recuperación directa sobre un resultado cerrado sin
        // recuperación previa, posible en clientes anteriores para un modelo aplicado.
        var terminal = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = 123,
            EntitySequence = 2, Status = ExecutionQueueStatuses.Completed, JobType = ExecutionQueueTypes.AccessModelReconciliation };
        db.Add(terminal); await db.SaveChangesAsync(); db.Add(new ExecutionQueueItem { ParentExecutionQueueItemId = terminal.Id, Status = ExecutionQueueStatuses.Failed });
        await db.SaveChangesAsync(); var beforeClose = (await queue.GetAsync(terminal.PublicId))!;
        var closed = (await queue.CloseAdministrativeAsync(terminal.PublicId, new(beforeClose.RowVersion,
            beforeClose.AdministrativeClosureScopeVersion, "Seguimiento terminado", true)))!;
        Assert.False(closed.ActionCapabilities!.CanRecoverOperability.Visible);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RecoverOperabilityAsync(terminal.PublicId, new(closed.RowVersion, "No reabrir el resultado", true)));
    }

    private static async Task<(Actor Actor, ExecutionQueueItem Root, ExecutionQueueItem Failed, ExecutionQueueItem Unstarted, ExecutionQueueItemResource Reservation)> SeedAsync(SataxisDbContext db, bool hasUnstartedWork = true)
    {
        var user = new SysUser { Username = "followup-admin" }; var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(user, role); await db.SaveChangesAsync(); db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        var root = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = 123, EntitySequence = 1,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = "Deactivate", RequestedBySysUserId = user.Id, Status = ExecutionQueueStatuses.Failed,
            FinishedAt = DateTimeOffset.UtcNow, ErrorMessage = "Fallo revisado", ResultJson = "{\"original\":true}" };
        db.Add(root); await db.SaveChangesAsync();
        var failed = new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed,
            JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest, Attempts = 7, MaxAttempts = 7,
            FinishedAt = DateTimeOffset.UtcNow, ErrorMessage = "Fallo revisado" };
        var unstarted = new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id,
            Status = hasUnstartedWork ? ExecutionQueueStatuses.Queued : ExecutionQueueStatuses.Cancelled };
        var reservation = new ExecutionQueueItemResource { ExecutionQueueItemId = root.Id, ResourceKey = "model-entity:person:00000000000000000123" };
        db.AddRange(failed, unstarted, reservation); await db.SaveChangesAsync();
        return (new(user.PublicId), root, failed, unstarted, reservation);
    }

    private sealed record QueueResponse(string RowVersion, string AdministrativeClosureScopeVersion,
        OperationalRecoveryInfo? OperationalRecovery, AdministrativeClosureInfo? AdministrativeClosure,
        ExecutionQueueActionCapabilitiesDto ActionCapabilities);

    private sealed record Actor(Guid Id, bool ReadOnly = false) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => Id; public string Username => "followup-admin";
        public IReadOnlyList<string> Roles => ReadOnly ? [SysRoleCodes.ReadOnlyUser] : [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Pruebas de recuperación y seguimiento";
        public string CorrelationId => "recovery-followup"; public string RequestPath => ""; public string HttpMethod => "";
    }
}
