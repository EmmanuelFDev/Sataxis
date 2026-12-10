using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccessPolicyExceptionDecisionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Grant", false), InlineData("Grant", true)]
    [InlineData("ExtendValidity", false), InlineData("ExtendValidity", true)]
    [InlineData("UpdateAttributes", false), InlineData("UpdateAttributes", true)]
    [InlineData("Revoke", false), InlineData("Revoke", true)]
    public async Task ExceptionCommandNotifiesItsOwnApproverAndAppliesOnlyTheApprovedDecision(string operation, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "solicita", Email = "solicita@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprueba", Email = "aprueba@example.invalid", DisplayName = "Aprobador", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(requester, approver, role, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id },
            new ActionGovernancePolicy { Code = "EXCEPCION", Name = "Decisión propia de excepción", EntityType = nameof(AccessPolicyException),
                OperationType = operation, ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active,
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        var expiry = DateTimeOffset.UtcNow.AddDays(5); AccessPolicyException? original = null;
        if (operation != "Grant") { original = new() { Justification = "Conservar", ExpiresAt = expiry, Status = "Active", ApprovedBySysUserId = requester.Id }; db.Add(original); }
        await db.SaveChangesAsync(); var service = Service(db, requester);
        var desiredExpiry = operation == "ExtendValidity" ? expiry.AddDays(3) : expiry;
        if (operation == "Revoke") Assert.Equal(UseCaseHttpStatus.Created, (await service.RevokeAsync(original!.PublicId, "Riesgo retirado")).Status);
        else Assert.Equal(UseCaseHttpStatus.Created, (await service.SaveAsync(original?.PublicId, new AccessPolicyException
            { Justification = operation is "Grant" or "UpdateAttributes" ? "Justificación aprobada" : "Conservar", ExpiresAt = desiredExpiry,
                RowVersion = original?.RowVersion ?? [] }, operationReason: "Decisión humana sobre la excepción")).Status);
        db.ChangeTracker.Clear(); var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(nameof(AccessPolicyException), task.EntityType); Assert.Equal(operation, task.OperationType);
        using (var payload = System.Text.Json.JsonDocument.Parse(task.PayloadJson))
            Assert.Equal(operation == "Revoke" ? "Riesgo retirado" : "Decisión humana sobre la excepción",
                payload.RootElement.GetProperty("reason").GetString());
        var entity = await db.AccessPolicyExceptions.SingleAsync(); var pendingVersion = entity.RowVersion.ToArray();
        var pendingStatus = entity.Status; var pendingReason = entity.Justification; var pendingExpiry = entity.ExpiresAt;
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        async Task<UseCaseResponse> Apply() => operation == "Revoke" ? await Service(db, requester).ApplyRevokeByInternalIdAsync(entity.Id, task.Id)
            : await Service(db, requester).ApplyChangeByInternalIdAsync(entity.Id, task.Id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.NotEqual(UseCaseHttpStatus.Ok, (await Apply()).Status);
        await using (var unchanged = fixture.CreateContext())
        {
            var row = await unchanged.AccessPolicyExceptions.SingleAsync(); Assert.Equal(pendingVersion, row.RowVersion);
            Assert.Equal(pendingStatus, row.Status); Assert.Equal(pendingReason, row.Justification); Assert.Equal(pendingExpiry, row.ExpiresAt);
        }
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId, new("Aprobada", flow.PublicId))
            : await decisions.RejectAsync(task.PublicId, new("Rechazada", flow.PublicId))).Status);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var result = await Apply(); Assert.Equal(approve, result.Status == UseCaseHttpStatus.Ok);
        await using var verify = fixture.CreateContext(); var saved = await verify.AccessPolicyExceptions.IgnoreQueryFilters().SingleAsync();
        var evidence = await verify.AccessChangeEntitySnapshots.SingleAsync(); Assert.Equal(approve, evidence.AppliedAt.HasValue);
        if (!approve)
        {
            Assert.True(operation == "Grant" ? saved.Status != "Active" || saved.IsDeleted : saved.Status == "Active" && !saved.IsDeleted);
            if (operation != "Grant") { Assert.Equal("Conservar", saved.Justification); Assert.Equal(expiry, saved.ExpiresAt); }
            return;
        }
        Assert.False(saved.IsDeleted); Assert.Equal(operation == "Revoke" ? "Revoked" : "Active", saved.Status);
        Assert.Equal(desiredExpiry, saved.ExpiresAt);
        Assert.Equal(operation is "Grant" or "UpdateAttributes" ? "Justificación aprobada" : "Conservar", saved.Justification);
        var audit = await verify.AuditLogs.Where(x => x.Action == operation && x.TargetEntityPublicId == saved.PublicId
            && x.OperationReasonContextJson != "{}").OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal(operation == "Revoke" ? "Riesgo retirado" : "Decisión humana sobre la excepción", audit.Justification);
        using (var context = System.Text.Json.JsonDocument.Parse(audit.OperationReasonContextJson))
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        var appliedVersion = saved.RowVersion.ToArray(); var audits = await verify.AuditLogs.CountAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Apply()).Status);
        await using var replay = fixture.CreateContext(); Assert.Equal(appliedVersion, (await replay.AccessPolicyExceptions.SingleAsync()).RowVersion);
        Assert.Equal(audits, await replay.AuditLogs.CountAsync()); Assert.Equal(evidence.AppliedAt, (await replay.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private static AccessPolicyExceptionLifecycleService Service(SataxisDbContext db, SysUser user) =>
        new(db, new AccessChangeTaskApplicationService(db, new Actor(user)), PartialUpdateSqlFixture.Audit(db));
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de excepciones"; public string CorrelationId => "excepcion-decision";
        public string RequestPath => "/api/accesspolicyexceptions"; public string HttpMethod => "POST";
    }
}
