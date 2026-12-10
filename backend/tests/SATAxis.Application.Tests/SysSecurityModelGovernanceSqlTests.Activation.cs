using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task InactiveGroupActivationWaitsForItsOwnDecisionAndKeepsItsRoles(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, _) = await SeedAsync(db);
        group.IsActive = false;
        await db.SaveChangesAsync();
        var service = Service(db, requester);
        var roles = (await service.GetGroupRolesAsync(group.PublicId)).Value!;
        var result = await service.UpdateGroupAsync(group.PublicId,
            GroupRequest((await service.GetGroupAsync(group.PublicId))!, group.Name, true, [first.PublicId], roles.CollectionVersion));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.Value!.GovernedTask!.Id);
        Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        Assert.False((await db.SysGroups.AsNoTracking().SingleAsync(x => x.Id == group.Id)).IsActive);
        if (approve)
        {
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, service, task);
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
                .RejectAsync(task.PublicId, new("Se mantiene el grupo inactivo", flow.PublicId))).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve, (await verify.SysGroups.SingleAsync(x => x.Id == group.Id)).IsActive);
        Assert.Equal(first.Id, (await verify.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt.HasValue);
    }
}
