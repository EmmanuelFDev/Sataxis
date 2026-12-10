using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, false), InlineData(true, true), InlineData(false, false), InlineData(false, true)]
    public async Task TechnicalAccessDeactivationUsesItsOwnApprovalWithoutChangingTheDefinition(bool role, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture); await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        db.Add(TechnicalPolicy(role ? nameof(TechnicalRole) : nameof(TechnicalPermission), ExecutionOperationTypes.Deactivate, approver));
        await db.SaveChangesAsync();
        var model = GovernanceService(db, requester);
        var taskId = role ? (await model.SaveTechnicalRoleAsync(seed.Role,
            PutTechnicalRoleRequest.From((await model.GetTechnicalRoleAsync(seed.Role))!).ToSaveRequest() with { Status = "Inactive", Reason = "Desactivar el Rol Técnico" })).ModelChangeTaskId!.Value
            : (await model.SaveTechnicalPermissionAsync(seed.Permission,
                PutTechnicalPermissionRequest.From((await model.GetTechnicalPermissionAsync(seed.Permission))!).ToSaveRequest() with { Status = "Inactive", Reason = "Desactivar el Permiso Técnico" })).ModelChangeTaskId!.Value;
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        Assert.Equal(ExecutionOperationTypes.Deactivate, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == taskId && x.IsCurrent);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, taskId, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new GovernanceActor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(taskId)
            : await decisions.RejectAsync(taskId, new("No desactivar"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve ? "Inactive" : "Active", role ? (await verify.TechnicalRoles.SingleAsync()).Status
            : (await verify.TechnicalPermissions.SingleAsync()).Status);
        Assert.Equal(role ? "Rol" : "Permiso", role ? (await verify.TechnicalRoles.SingleAsync()).Name
            : (await verify.TechnicalPermissions.SingleAsync()).Name);
        Assert.Equal(5, await verify.TechnicalPermissionOperations.CountAsync());
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        if (approve) await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
    }
}
