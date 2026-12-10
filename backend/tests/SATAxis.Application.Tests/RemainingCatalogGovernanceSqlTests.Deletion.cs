using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task SoDRuleDeletionUsesItsApprovalPolicyAndAlwaysPreservesHistoricalFindings(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, first, second) = await SeedAsync(db);
        var service = Rules(db, requester);
        var created = await service.SaveDefinitionAsync(null, RuleRequest(first, second));
        var creation = await TaskAsync(db, created.Value!.GovernedTask!);
        await ApproveAllAsync(db, approver, creation);
        await ApplyAsync(db, requester, creation);
        await CompleteAsync(db, creation);
        var rule = await db.SoDRules.SingleAsync(x => x.PublicId == created.Value.Id);
        var finding = new SoDViolation { SoDRuleId = rule.Id, Status = "Open", Severity = "High", Details = "Hallazgo histórico conservado" };
        db.Add(finding);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => service.DeleteAsync(rule.PublicId));
        const string deletionReason = "Baja de regla SoD con hallazgos históricos conservados.";
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteAsync(rule.PublicId, operationReason: deletionReason)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Delete);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        Assert.Single(await db.UserNotifications.Where(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.ApprovalWorkflowId == flow.PublicId).ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteByInternalIdAsync(rule.Id, task.Id));
        if (approve)
        {
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, requester, task);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteByInternalIdAsync(rule.Id, task.Id)).Status);
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver)
                .RejectAsync(task.PublicId, new("Se conserva la regla efectiva", flow.PublicId))).Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteByInternalIdAsync(rule.Id, task.Id));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve, (await verify.SoDRules.IgnoreQueryFilters().SingleAsync(x => x.Id == rule.Id)).IsDeleted);
        var preserved = await verify.SoDViolations.IgnoreQueryFilters().SingleAsync(x => x.Id == finding.Id);
        Assert.False(preserved.IsDeleted);
        Assert.Equal("Open", preserved.Status);
        Assert.Equal("Hallazgo histórico conservado", preserved.Details);
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt.HasValue);
        if (approve)
        {
            var deletionAudit = await verify.AuditLogs.SingleAsync(x => x.Action == "Delete" && x.TargetEntityType == nameof(SoDRule));
            Assert.Equal(deletionReason, deletionAudit.Justification);
            using var reasonContext = JsonDocument.Parse(deletionAudit.OperationReasonContextJson);
            Assert.Equal(task.PublicId, reasonContext.RootElement.GetProperty("originTaskId").GetGuid());
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task UserDeletionUsesItsApprovalPolicyAndPreservesRoleAndGroupHistory(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, _) = await SeedAsync(db);
        var target = new SysUser { Username = "retiro", DisplayName = "Usuario para retirar", Email = "retiro@example.invalid", IsActive = false };
        var role = new SysRole { Code = "HISTORICO", Name = "Rol histórico", IsActive = true };
        var group = new SysGroup { Code = "HISTORICO", Name = "Grupo histórico", GroupSource = SysGroupSources.Internal, IsActive = true };
        db.AddRange(target, role, group);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = target.Id, SysRoleId = role.Id },
            new SysUserGroup { SysUserId = target.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal });
        await db.SaveChangesAsync();
        var service = Users(db, requester);
        const string deletionReason = "Retirar el Usuario de prueba conservando la historia de sus Roles y Grupos.";
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteSysUserAsync(target.PublicId, operationReason: deletionReason)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        using (var payload = JsonDocument.Parse(task.PayloadJson))
            Assert.Equal(deletionReason, payload.RootElement.GetProperty("reason").GetString());
        var flow = await db.ApprovalWorkflows.SingleAsync();
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteSysUserByInternalIdAsync(target.Id, task.Id));
        if (approve)
        {
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, requester, task);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteSysUserByInternalIdAsync(target.Id, task.Id)).Status);
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver)
                .RejectAsync(task.PublicId, new("Se conserva el usuario", flow.PublicId))).Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteSysUserByInternalIdAsync(target.Id, task.Id));
        }
        await using var verify = fixture.CreateContext();
        var user = await verify.SysUsers.IgnoreQueryFilters().SingleAsync(x => x.Id == target.Id);
        Assert.Equal(approve, user.IsDeleted);
        Assert.False(user.IsActive);
        Assert.Single(await verify.SysUserRoles.IgnoreQueryFilters().Where(x => x.SysUserId == target.Id && x.SysRoleId == role.Id).ToArrayAsync());
        Assert.Single(await verify.SysUserGroups.IgnoreQueryFilters().Where(x => x.SysUserId == target.Id && x.SysGroupId == group.Id).ToArrayAsync());
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
    }
}
