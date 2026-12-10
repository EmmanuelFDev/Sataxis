using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task TwoGroupEditorsCannotChangeTheSameUsersMembershipSnapshot(bool legacy)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, group, _, _) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: false);
        var other = new SysGroup { Code = "OTRO-GRUPO", Name = "Otro Grupo", IsActive = true }; db.Add(other); await db.SaveChangesAsync();
        var service = Service(db, requester);
        var first = await service.UpdateGroupAsync(group.PublicId, GroupAssignments((await service.GetGroupAsync(group.PublicId))!, [requester.PublicId]));
        Assert.Equal(OperationStatus.Success, first.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        if (legacy) { ModelAdmissionSqlTestEvidence.RemoveAdmission(task); await db.SaveChangesAsync(); }
        var notices = await db.NotificationOccurrences.CountAsync(); var flows = await db.ApprovalWorkflows.CountAsync();
        var result = await service.UpdateGroupAsync(other.PublicId, GroupAssignments((await service.GetGroupAsync(other.PublicId))!, [requester.PublicId]));
        Assert.Equal(OperationStatus.Conflict, result.Status);
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync()); Assert.Equal(flows, await db.ApprovalWorkflows.CountAsync());
        Assert.Empty(await db.SysUserGroups.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task GroupAndAssignedRoleCannotFreezeEachOthersPendingDefinition(bool groupFirst)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _, group, role, _) = await SeedAsync(db);
        var service = Service(db, requester);
        var originalGroup = (await service.GetGroupAsync(group.PublicId))!;
        var originalRole = (await service.GetRoleAsync(role.PublicId))!;
        async Task<(OperationStatus Status, string? Error)> Group()
        {
            var result = await service.UpdateGroupAsync(group.PublicId,
                GroupAssignments(originalGroup, originalGroup.SysUserIds, "Nombre propuesto"));
            return (result.Status, result.Error);
        }
        async Task<(OperationStatus Status, string? Error)> Role()
        {
            var result = await service.UpdateRoleAsync(role.PublicId,
                RoleAssignments(originalRole, originalRole.SysUserIds, originalRole.SysGroupIds, "Nombre propuesto"));
            return (result.Status, result.Error);
        }
        Assert.Equal(OperationStatus.Success, (groupFirst ? await Group() : await Role()).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.CountAsync(); var notices = await db.NotificationOccurrences.CountAsync();
        var blocked = groupFirst ? await Role() : await Group();
        Assert.Equal(OperationStatus.Conflict, blocked.Status);
        Assert.Contains("Existe un cambio pendiente", blocked.Error);
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(flows, await db.ApprovalWorkflows.CountAsync());
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
        Assert.Equal(originalGroup.RowVersion, (await db.SysGroups.AsNoTracking().SingleAsync(x => x.Id == group.Id)).RowVersion);
        Assert.Equal(originalRole.RowVersion, (await db.SysRoles.AsNoTracking().SingleAsync(x => x.Id == role.Id)).RowVersion);
    }
}
