using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccessPolicyExceptionDecisionSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ExceptionExtensionAndJustificationKeepIndependentFlowsAndApplyOrRejectTogether(bool rejectLast)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "solicita", Email = "solicita@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprueba", Email = "aprueba@example.invalid", DisplayName = "Aprobador", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(requester, approver, role, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        foreach (var operation in new[] { ExecutionOperationTypes.ExtendValidity, ExecutionOperationTypes.UpdateAttributes })
            db.Add(new ActionGovernancePolicy { Code = operation, Name = "Decisión de " + operation, EntityType = nameof(AccessPolicyException),
                OperationType = operation, ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active,
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        var expiry = DateTimeOffset.UtcNow.AddDays(5);
        var entity = new AccessPolicyException { Justification = "Conservar", ExpiresAt = expiry, Status = "Active", ApprovedBySysUserId = requester.Id };
        db.Add(entity); await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, requester).SaveAsync(entity.PublicId,
            new AccessPolicyException { Justification = "Justificación propuesta", ExpiresAt = expiry.AddDays(3), RowVersion = entity.RowVersion },
            operationReason: "Prórroga con nueva justificación")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, flows.Length);
        var notices = await db.UserNotifications.Include(x => x.Occurrence).Where(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.Kind == "ApprovalPending").ToArrayAsync();
        Assert.Equal(2, notices.Length); foreach (var flow in flows) Assert.Single(notices, x => x.Occurrence.ApprovalWorkflowId == flow.PublicId);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Primer flujo", flows[0].PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, requester).ApplyChangeByInternalIdAsync(entity.Id, task.Id)).Status);
        await using (var pending = fixture.CreateContext())
        { var current = await pending.AccessPolicyExceptions.SingleAsync(); Assert.Equal("Conservar", current.Justification); Assert.Equal(expiry, current.ExpiresAt); }
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (rejectLast ? await decisions.RejectAsync(task.PublicId, new("Rechazar el conjunto", flows[1].PublicId))
            : await decisions.ApproveAsync(task.PublicId, new("Segundo flujo independiente", flows[1].PublicId))).Status);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(!rejectLast, (await Service(db, requester).ApplyChangeByInternalIdAsync(entity.Id, task.Id)).Status == UseCaseHttpStatus.Ok);
        await using var verify = fixture.CreateContext(); var saved = await verify.AccessPolicyExceptions.SingleAsync();
        Assert.Equal(rejectLast ? "Conservar" : "Justificación propuesta", saved.Justification);
        Assert.Equal(rejectLast ? expiry : expiry.AddDays(3), saved.ExpiresAt);
        Assert.Equal(!rejectLast, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        var finalFlows = await verify.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal("Approved", finalFlows[0].Status);
        Assert.Equal(rejectLast ? "Rejected" : "Approved", finalFlows[1].Status);
    }
}
