using SATAxis.Application.Auth;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Theory]
    [InlineData("Paused", false, false)]
    [InlineData("Paused", true, true)]
    [InlineData("Queued", true, true)]
    [InlineData("Scheduled", true, true)]
    [InlineData("Retry", true, true)]
    [InlineData("Running", true, false)]
    [InlineData("Failed", true, false)]
    [InlineData("Cancelled", true, false)]
    public async Task ResumeRequiresAnOperationalPause(string status, bool pauseRequested, bool allowed)
    {
        await using var db = CreateDatabase();
        var job = new ExecutionQueueItem { JobType = "Test.Control", Status = status, PauseRequested = pauseRequested };
        db.Add(job); await db.SaveChangesAsync();
        var dto = (await new ExecutionQueueService(db).GetByInternalIdAsync(job.Id))!;
        Assert.Equal(allowed, ExecutionQueueActionPolicy.Evaluate(dto, true).CanResume.Allowed);
        Assert.False(ExecutionQueueActionPolicy.Evaluate(dto, false).CanResume.Allowed);
        Assert.All(Capabilities(ExecutionQueueActionPolicy.Evaluate(dto, false)), action => Assert.False(action.Visible));
    }

    [Fact]
    public async Task PendingModelApprovalsCannotBeBypassedByPauseResumeOrRetry()
    {
        await using var db = CreateDatabase();
        var approver = new SysUser { Username = "pending-approver" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddInitialRoleGrants(role);
        db.AddRange(approver, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Paused, PauseRequested = true, PayloadJson = JsonSerializer.Serialize(new { requiredApprovalCount = 1, approvalLevels = new[] { new ApprovalLevelDefinition { UserId = approver.PublicId } } }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            ResultJson = "{\"approved\":true,\"approvalCount\":1}" };
        db.Add(job); await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        Assert.Contains("flujos", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResumeByInternalIdAsync(job.Id, "Continuar"))).Message);
        job.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RetryByInternalIdAsync(job.Id));
        Assert.Equal(ExecutionQueueStatuses.Failed, job.Status);
        Assert.Empty(await db.ExecutionQueueItemLogs.ToListAsync());
    }

    [Fact]
    public async Task ManualModelDispatchCannotBeStartedFromWorkerEvenWhenNoApprovalsAreRequired()
    {
        await using var db = CreateDatabase();
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Paused, PayloadJson = "{\"requiredApprovalCount\":0}" };
        db.Add(job); await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PauseByInternalIdAsync(job.Id, "Pausar"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResumeByInternalIdAsync(job.Id, "Continuar"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteBulkActionAsync(new([job.PublicId], "resume", "Continuar")));
        Assert.False(job.PauseRequested);
        Assert.Equal(ExecutionQueueStatuses.Paused, job.Status);
    }

    [Theory]
    [InlineData("SUPER_ADMIN", true, true, true)]
    [InlineData("IAM_ADMIN", true, true, true)]
    [InlineData("REMEDIATOR", false, true, true)]
    [InlineData("CERTIFIER", false, false, true)]
    [InlineData("AUDITOR", false, false, false)]
    [InlineData("READ_ONLY_USER", false, false, false)]
    [InlineData("CONNECTOR_OPERATOR", false, false, false)]
    public void AccessActionPermissionsMatchTheEndpointRoles(string role, bool admin, bool execute, bool verify)
    {
        var permissions = GovernedOperationPermissions.FromKeys(ResourcePermissionCatalog.InitialPermissions(role));
        Assert.Equal(admin, permissions.WorkerKeys.Contains(WorkerPermissions.CloseAdministrative));
        var approved = ActionRow("Approved", automatic: false);
        var actions = AccessRemediationActionPolicy.Evaluate(approved, permissions);
        Assert.Equal(execute, actions.CanAssign.Allowed);
        Assert.Equal(verify, actions.CanCompleteManual.Allowed);
        Assert.Equal(verify || role == "AUDITOR", actions.CanRegisterException.Allowed);
        Assert.False(actions.CanApprove.Allowed);
        Assert.Equal(execute, AccessRemediationActionPolicy.Evaluate(approved with { IsAutomatic = true }, permissions).CanQueue.Allowed);
        Assert.Equal(verify, AccessRemediationActionPolicy.Evaluate(approved with { Status = "VerificationPending" }, permissions).CanVerify.Allowed);
    }

    [Theory]
    [InlineData("Queued")]
    [InlineData("Scheduled")]
    [InlineData("Running")]
    [InlineData("Retry")]
    [InlineData("Paused")]
    public void AccessActionsAreUnavailableDuringExecutionOrObservation(string activeStatus)
    {
        var row = ActionRow("Approved", false);
        var actor = GovernedOperationPermissions.FromKeys(ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.SuperAdministrator));
        foreach (var variant in new[] { row with { ExecutionQueueStatus = activeStatus },
            row with { Observation = new(Guid.NewGuid(), activeStatus, null, null, "{}", "") } })
        {
            var actions = AccessRemediationActionPolicy.Evaluate(variant, actor);
            Assert.False(actions.CanAssign.Allowed); Assert.False(actions.CanCompleteManual.Allowed);
            Assert.False(actions.CanRegisterException.Allowed); Assert.False(actions.CanQueue.Allowed);
            Assert.False(actions.CanBulkSelect.Allowed);
        }
    }

    [Theory]
    [InlineData("Created", false, 0, 0, true)]
    [InlineData("Created", false, 1, 0, false)]
    [InlineData("Created", false, 1, 1, false)]
    [InlineData("Created", true, 0, 0, false)]
    [InlineData("PendingApproval", false, 0, 0, false)]
    [InlineData("Approved", false, 1, 1, true)]
    [InlineData("Approved", false, 1, 0, false)]
    [InlineData("Failed", false, 0, 0, false)]
    [InlineData("VerificationPending", false, 0, 0, false)]
    public void ManualCompletionWithoutApprovalsUsesTheSameStateAndPermissionGates(
        string status, bool automatic, int required, int obtained, bool allowed)
    {
        var row = ActionRow(status, automatic) with { RequiredApprovalCount = required, ApprovalCount = obtained };
        var actor = GovernedOperationPermissions.FromKeys(ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.SuperAdministrator));
        Assert.Equal(allowed, AccessRemediationActionPolicy.Evaluate(row, actor).CanCompleteManual.Allowed);
        Assert.False(AccessRemediationActionPolicy.Evaluate(row,
            GovernedOperationPermissions.FromKeys(ResourcePermissionCatalog.InitialPermissions("READ_ONLY_USER"))).CanCompleteManual.Allowed);
        Assert.False(AccessRemediationActionPolicy.Evaluate(row, actor, hasProcessing: true).CanCompleteManual.Allowed);
        Assert.False(AccessRemediationActionPolicy.Evaluate(row, actor, manualBlockReason: "Falta una Cuenta receptora verificada.")
            .CanCompleteManual.Allowed);
        if (status == "Created")
        {
            var actions = AccessRemediationActionPolicy.Evaluate(row, actor);
            Assert.False(actions.CanApprove.Allowed);
            Assert.False(actions.CanReject.Allowed);
            Assert.False(actions.CanQueue.Allowed);
        }
    }

    [Fact]
    public void AccessRecalculationRejectsHistoricalExecutionAndAmbiguousTargets()
    {
        var actor = GovernedOperationPermissions.FromKeys(ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.SuperAdministrator));
        var row = ActionRow("Created", false) with { RemediationType = "GovernedPermissionRevoke" };
        Assert.True(AccessRemediationActionPolicy.Evaluate(row, actor).CanRecalculate.Allowed);
        Assert.False(AccessRemediationActionPolicy.Evaluate(row, actor, hasExecutionHistory: true).CanRecalculate.Allowed);
        Assert.False(AccessRemediationActionPolicy.Evaluate(row with { TechnicalRoleId = Guid.NewGuid() }, actor).CanRecalculate.Allowed);
        Assert.False(AccessRemediationActionPolicy.Evaluate(row, actor, hasProcessing: true).CanRecalculate.Allowed);
    }

    [Fact]
    public void AccessTechnicalPreflightIsVisibleOnlyToAnAuthorizedCandidate()
    {
        var row = ActionRow("Approved", true) with { QueueBlockReason = "El contenedor está bloqueado." };
        var admin = AccessRemediationActionPolicy.Evaluate(row, GovernedOperationPermissions.FromKeys(ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.IamAdministrator)));
        Assert.False(admin.CanQueue.Allowed); Assert.True(admin.CanQueue.Visible);
        var reader = AccessRemediationActionPolicy.Evaluate(row, GovernedOperationPermissions.FromKeys(ResourcePermissionCatalog.InitialPermissions(SysRoleCodes.ReadOnlyUser)));
        Assert.False(reader.CanQueue.Allowed); Assert.False(reader.CanQueue.Visible);
    }

    [Fact]
    public void AgileAcknowledgementRequiresACompletedTaskThatStillNeedsAcknowledgement()
    {
        var task = new ExecutionQueueItem { EntityType = "AgileExpiration:AgileRole:1", Status = "Completed",
            PayloadJson = "{\"requiresAcknowledgement\":true}", ResultJson = "{}" };
        Assert.Empty(AgileExpirationService.AcknowledgementBlockReason(task));
        task.ResultJson = "{\"acknowledged\":true}";
        Assert.NotEmpty(AgileExpirationService.AcknowledgementBlockReason(task));
        task.ResultJson = "{}"; task.PayloadJson = "{}";
        Assert.NotEmpty(AgileExpirationService.AcknowledgementBlockReason(task));
    }

    private static IEnumerable<OperationActionCapabilityDto> Capabilities(ExecutionQueueActionCapabilitiesDto actions)
        => [actions.CanPause, actions.CanResume, actions.CanRetry, actions.CanCancel, actions.CanObserve];

    [Fact]
    public async Task UnscopedRealtimeDoesNotPublishPersonalActionCapabilities()
    {
        await using var db = CreateDatabase();
        var job = new ExecutionQueueItem { JobType = "Test.Control", Status = ExecutionQueueStatuses.Running };
        db.Add(job); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var cursor = (await queue.RealtimeChangesAsync(null)).Cursor;
        db.Add(new ExecutionQueueItemLog { ExecutionQueueItemId = job.Id, Level = "Information", Message = "Cambio de estado." });
        await db.SaveChangesAsync();
        Assert.Null(Assert.Single((await queue.RealtimeChangesAsync(cursor)).Items).ActionCapabilities);
    }

    [Fact]
    public async Task AgileExtensionProjectionRejectsStaleExpirationAndPendingAssignmentRemoval()
    {
        await using var db = CreateDatabase();
        var expiration = DateTimeOffset.UtcNow.AddDays(10);
        var role = new AgileRole { Code = "ROLE-ACTIONS", Name = "Rol de prueba", Status = "Active", ValidTo = expiration };
        db.Add(role); await db.SaveChangesAsync();
        var task = new ExecutionQueueItem { Id = 991, EntityType = $"AgileExpiration:AgileRole:{expiration.UtcTicks}",
            EntityId = role.Id, Status = ExecutionQueueStatuses.Paused, PayloadJson = "{\"sourceType\":\"AgileRole\"}" };
        var service = new AgileExpirationService(db);
        Assert.Empty((await service.ExtensionBlockReasonsAsync([task], default))[task.Id]);
        role.ValidTo = expiration.AddDays(2); await db.SaveChangesAsync();
        Assert.Contains("vencimiento", (await service.ExtensionBlockReasonsAsync([task], default))[task.Id]);
        var assignment = new PersonAgileRoleAssignment { PersonId = 1, AgileRoleId = role.Id, Status = "Active",
            EndDate = expiration, RemovalRequestedAt = DateTimeOffset.UtcNow };
        db.Add(assignment); await db.SaveChangesAsync();
        task.EntityId = assignment.Id; task.EntityType = $"AgileExpiration:PersonAgileRoleAssignment:{expiration.UtcTicks}";
        task.PayloadJson = "{\"sourceType\":\"PersonAgileRoleAssignment\"}";
        Assert.Contains("baja solicitada", (await service.ExtensionBlockReasonsAsync([task], default))[task.Id]);
    }

    [Theory]
    [InlineData("Queued")]
    [InlineData("Running")]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    [InlineData("Rejected")]
    public void AgileExtensionRejectsTasksThatAreCommittedOrTerminal(string status)
        => Assert.NotEmpty(AgileExpirationService.ExtensionStateBlockReason(new ExecutionQueueItem
            { EntityType = "AgileExpiration:AgileRole:1", Status = status }));

    [Fact]
    public async Task ObservationRejectsAMissingExplicitRecipientInsteadOfUsingAnotherRelationship()
    {
        await using var db = CreateDatabase();
        var task = new AccessRemediationTask { Id = 991, Status = "Failed", AccountId = 1, BusinessApplicationId = 1,
            ConnectorId = 1, TechnicalPermissionId = 1, ApplicationConnectorAccountRecipientId = 1, IsDryRunOnly = false };
        var result = (await AccessRemediationObservationTarget.ValidateAsync(db, [task], default))[task.Id];
        Assert.Null(result.Fingerprint); Assert.Contains("destinatario original", result.BlockReason);
    }

    private static AccessRemediationOperationalRow ActionRow(string status, bool automatic)
        => JsonSerializer.Deserialize<AccessRemediationOperationalRow>(JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid(), status, isAutomatic = automatic, isDryRunOnly = false,
            technicalPermissionId = Guid.NewGuid(), certificationItemId = Guid.NewGuid(),
            requiredApprovalCount = 0, approvalCount = 0, executionQueueStatus = "", justification = "", resultSummary = "{}"
        }), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
}
