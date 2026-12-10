using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task InactiveSoDRuleActivationWaitsForItsOwnDecision(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, first, second) = await SeedAsync(db);
        var service = Rules(db, requester);
        var created = await service.SaveDefinitionAsync(null, RuleRequest(first, second) with { Status = "Inactive" });
        var creation = await TaskAsync(db, created.Value!.GovernedTask!);
        await ApproveAllAsync(db, approver, creation);
        await ApplyAsync(db, requester, creation);
        await CompleteAsync(db, creation);
        var current = (await service.GetDefinitionAsync(created.Value.Id))!;
        var node = JsonSerializer.SerializeToNode(PutSoDRuleRequest.From(current), GovernedJson)!.AsObject();
        node["status"] = "Active";
        var request = node.Deserialize<PutSoDRuleRequest>(GovernedJson)!;
        var result = await service.SaveDefinitionAsync(current.Id, RuleRequest(first, second) with { Status = "Active" }, request);
        var task = await TaskAsync(db, result.Value!.GovernedTask!);
        Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
        Assert.Equal("Inactive", (await service.GetDefinitionAsync(current.Id))!.Status);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        if (approve)
        {
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, requester, task);
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver)
                .RejectAsync(task.PublicId, new("Se mantiene la regla inactiva", flow.PublicId))).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve ? "Active" : "Inactive", (await verify.SoDRules.SingleAsync(x => x.PublicId == current.Id)).Status);
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt.HasValue);
        Assert.Empty(await verify.SoDViolations.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task InactiveSystemUserActivationWaitsForItsOwnDecisionWithoutChangingMemberships(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, _) = await SeedAsync(db);
        var target = new SysUser { Username = "inactivo", DisplayName = "Usuario inactivo", Email = "inactivo@example.invalid", IsActive = false };
        db.Add(target);
        await db.SaveChangesAsync();
        var service = Users(db, requester);
        var current = (await service.GetSysUserAsync(target.PublicId))!;
        var result = await service.UpdateSysUserAsync(target.PublicId, new PutSysUserRequest
        {
            Username = current.Username, DisplayName = current.DisplayName, Email = current.Email,
            IsActive = true, PersonId = null, RowVersion = current.RowVersion,
            SysGroupIds = [], SysRoleIds = [], SysGroupCollectionVersion = current.SysGroupCollectionVersion,
            SysRoleCollectionVersion = current.SysRoleCollectionVersion,
            OperationReason = "Activar usuario de prueba."
        });
        var task = await TaskAsync(db, result.Value!.GovernedTask!);
        Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
        Assert.False((await db.SysUsers.AsNoTracking().SingleAsync(x => x.Id == target.Id)).IsActive);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        if (approve)
        {
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, requester, task);
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver)
                .RejectAsync(task.PublicId, new("Se mantiene el usuario inactivo", flow.PublicId))).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve, (await verify.SysUsers.SingleAsync(x => x.Id == target.Id)).IsActive);
        Assert.Empty(await verify.SysUserRoles.Where(x => x.SysUserId == target.Id).ToArrayAsync());
        Assert.Empty(await verify.SysUserGroups.Where(x => x.SysUserId == target.Id).ToArrayAsync());
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt.HasValue);
    }
}
