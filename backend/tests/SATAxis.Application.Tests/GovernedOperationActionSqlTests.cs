using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class GovernedOperationActionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerProjectionUsesCurrentPermissionsAndRequiresEveryIndependentApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var reviewer = new Person { FirstName = "Revisor", LastName = "de acciones", EmploymentStatus = "Active" };
        db.Add(reviewer); await db.SaveChangesAsync();
        var user = new SysUser { Username = "action-review", DisplayName = "Revisión de acciones", PersonId = reviewer.Id };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(user, role); await db.SaveChangesAsync();
        var membership = new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id };
        db.Add(membership); await db.SaveChangesAsync();
        var actor = new ActionActor(user.PublicId);
        var requirements = new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Deactivate }
            .Select(operation => new ModelChangeApprovalRequirement(operation, null, "Política de prueba", null, "RequireApproval", 1,
                false, [new ApprovalLevelDefinition { UserId = user.PublicId }])).ToArray();
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Paused, PauseRequested = true,
            PayloadJson = JsonSerializer.Serialize(new { requiredApprovalCount = 2,
                operationTypes = requirements.Select(x => x.OperationType), approvalRequirements = requirements }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        db.Add(job); await db.SaveChangesAsync();
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == job.PublicId && x.IsCurrent)
            .OrderBy(x => x.OperationType).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        var queue = new ExecutionQueueService(db, actor);
        Assert.False((await queue.GetByInternalIdAsync(job.Id))!.ActionCapabilities!.CanResume.Allowed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.ResumeAsync(job.PublicId, "Continuar"));
        await new ApprovalWorkflowService(db).DecideAsync("Model", job.PublicId, actor, true,
            "Primera política aprobada", default, workflowId: flows[0].PublicId);
        await db.SaveChangesAsync();
        Assert.False((await queue.GetByInternalIdAsync(job.Id))!.ActionCapabilities!.CanResume.Allowed);
        var companion = new ExecutionQueueItem { JobType = "Test.Control", Status = ExecutionQueueStatuses.Paused, PauseRequested = true };
        db.Add(companion); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.ExecuteBulkActionAsync(new([companion.PublicId, job.PublicId], "resume", "Continuar")));
        Assert.True((await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == companion.Id)).PauseRequested);
        Assert.Equal(ExecutionQueueStatuses.Paused, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == companion.Id)).Status);
        Assert.False(await db.ExecutionQueueItemLogs.AnyAsync(x => x.ExecutionQueueItemId == companion.Id));
        await new ApprovalWorkflowService(db).DecideAsync("Model", job.PublicId, actor, true,
            "Segunda política aprobada", default, workflowId: flows[1].PublicId);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var resume = (await queue.GetByInternalIdAsync(job.Id))!.ActionCapabilities!.CanResume;
        Assert.True(resume.Allowed, resume.BlockReason);
        Assert.False((await new ExecutionQueueService(db, new ActionActor(user.PublicId, [SysRoleCodes.ReadOnlyUser]))
            .GetByInternalIdAsync(job.Id))!.ActionCapabilities!.CanResume.Allowed);
        var model = new AccessChangeTaskApplicationService(db, actor);
        // Todos los flujos completos no habilitan una nueva decisión.
        Assert.False((await model.GetByIdAsync(job.PublicId))!.DecisionCapability!.CanApprove);
        var manual = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = "BusinessApplication", Status = ExecutionQueueStatuses.Paused,
            PayloadJson = "{\"requiredApprovalCount\":0}", ResultJson = "{\"approved\":true}" };
        db.Add(manual); await db.SaveChangesAsync();
        Assert.True((await model.GetByIdAsync(manual.PublicId))!.DecisionCapability!.CanApply);
        // El despacho usa los permisos de menú persistidos, igual que ChangeTaskOperation.
        // La cola conserva además su autorización por roles de sesión.
        Assert.True((await new AccessChangeTaskApplicationService(db, new ActionActor(user.PublicId, [SysRoleCodes.ReadOnlyUser]))
            .GetByIdAsync(manual.PublicId))!.DecisionCapability!.CanApply);
        db.Remove(membership); await db.SaveChangesAsync();
        Assert.False((await queue.GetByInternalIdAsync(job.Id))!.ActionCapabilities!.CanResume.Allowed);
        var detail = (await model.GetByIdAsync(manual.PublicId))!;
        Assert.False(detail.DecisionCapability!.CanApply); Assert.False(detail.DecisionCapability.CanSchedule);
        Assert.False(detail.DecisionCapability.CanRevert); Assert.False(detail.DecisionCapability.CanRetryDispatch);
        await db.SysUserRoles.IgnoreQueryFilters().Where(x => x.Id == membership.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.IsDeleted, false));
        var resumed = (await queue.ResumeAsync(job.PublicId, "Continuar después de ambas aprobaciones"))!;
        Assert.Equal(ExecutionQueueStatuses.Queued, resumed.Status);
        Assert.NotNull(resumed.ActionCapabilities); Assert.False(resumed.ActionCapabilities!.CanResume.Allowed);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccessObservationBlocksAdministrativeActionsWithoutRetainingHeartbeatLocks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var task = new AccessRemediationTask { TaskNumber = "RMD-ACTIONS", Status = AccessRemediationStatuses.Approved,
            IsAutomatic = false, ResultSummary = "{}" };
        db.Add(task); await db.SaveChangesAsync();
        var oldActive = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationObservation,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(oldActive); await db.SaveChangesAsync();
        // La observación más reciente no puede ocultar una reserva anterior que sigue activa.
        db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationObservation,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Completed });
        await db.SaveChangesAsync();
        var user = new SysUser { Username = "observation-review" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administraci\u00f3n" };
        db.AddRange(user, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, new ActionActor(user.PublicId));
        var failedExecution = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Failed,
            ResultJson = "{\"externalMutationStarted\":false}" };
        db.Add(failedExecution); await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationObservation,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Completed });
        await db.SaveChangesAsync();
        await using (var controls = fixture.CreateContext())
        {
            var queue = new ExecutionQueueService(controls, new ActionActor(user.PublicId));
            var projected = (await queue.GetByInternalIdAsync(failedExecution.Id))!;
            Assert.False(projected.ActionCapabilities!.CanRetry.Allowed);
            Assert.False(projected.ActionCapabilities.CanObserve.Visible);
            await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryAsync(failedExecution.PublicId));
        }
        var row = (await service.GetOperationalAsync(task.PublicId))!;
        Assert.False(row.ActionCapabilities!.CanAssign.Allowed); Assert.False(row.ActionCapabilities.CanCompleteManual.Allowed);
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.AssignByInternalIdAsync(task.Id, 1));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CompleteManualByInternalIdAsync(task.Id,
                new("Resultado", "Evidencia", "Revisión")));
            await using var heartbeat = fixture.CreateContext();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == oldActive.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow)
                    .SetProperty(x => x.ProgressPercent, 37), deadline.Token));
            await transaction.RollbackAsync();
        }
        Assert.Equal(AccessRemediationStatuses.Approved, (await db.AccessRemediationTasks.AsNoTracking().SingleAsync()).Status);
        await db.Entry(oldActive).ReloadAsync();
        oldActive.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        Assert.True((await service.GetOperationalAsync(task.PublicId))!.ActionCapabilities!.CanAssign.Allowed);
        Assert.True((await new ExecutionQueueService(db, new ActionActor(user.PublicId))
            .GetByInternalIdAsync(failedExecution.Id))!.ActionCapabilities!.CanRetry.Allowed);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FutureExpirationCanResumeItsOperationalPauseButCannotRetryEarlyOrBypassApprovals()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "expiration-action-review" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(user, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var due = DateTimeOffset.UtcNow.AddDays(2);
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = "AgileExpiration:PersonAgileRoleAssignment", Status = ExecutionQueueStatuses.Paused, PauseRequested = true,
            PauseReason = "Mantenimiento", AvailableAt = due, PayloadJson = JsonSerializer.Serialize(new { expirationAt = due, requiredApprovalCount = 0 }) };
        db.Add(item); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new ActionActor(user.PublicId));
        Assert.True((await queue.GetByInternalIdAsync(item.Id))!.ActionCapabilities!.CanResume.Allowed);
        var resumed = await queue.ResumeAsync(item.PublicId, "Conservar la programación");
        Assert.Equal(ExecutionQueueStatuses.Scheduled, resumed!.Status); Assert.Equal(due, resumed.AvailableAt);
        item.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        var failed = (await queue.GetByInternalIdAsync(item.Id))!;
        Assert.False(failed.ActionCapabilities!.CanRetry.Allowed); Assert.Contains("antes de", failed.ActionCapabilities.CanRetry.BlockReason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryAsync(item.PublicId));
        item.Status = ExecutionQueueStatuses.Paused; item.PauseRequested = true;
        item.PayloadJson = JsonSerializer.Serialize(new { expirationAt = due, requiredApprovalCount = 1 }); await db.SaveChangesAsync();
        Assert.False((await queue.GetByInternalIdAsync(item.Id))!.ActionCapabilities!.CanResume.Allowed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.ResumeAsync(item.PublicId, "No omitir aprobaciones"));
        Assert.Equal(due, item.AvailableAt);
        var invalid = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = "AccessPolicyExceptionExpiration:AccessPolicyException", Status = ExecutionQueueStatuses.Paused,
            PauseRequested = true, AvailableAt = due, PayloadJson = "{\"requiredApprovalCount\":0}" };
        db.Add(invalid); await db.SaveChangesAsync();
        var invalidView = (await queue.GetByInternalIdAsync(invalid.Id))!;
        Assert.False(invalidView.ActionCapabilities!.CanResume.Allowed);
        Assert.Contains("fecha", invalidView.ActionCapabilities.CanResume.BlockReason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.ResumeAsync(invalid.PublicId, "No omitir la definición inválida"));
    }

    private sealed record ActionActor(Guid Id, IReadOnlyList<string>? SessionRoles = null) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => Id;
        public string Username => "action-review";
        public IReadOnlyList<string> Roles => SessionRoles ?? [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Pruebas de acciones";
        public string CorrelationId => "action-review"; public string RequestPath => ""; public string HttpMethod => "";
    }
}
