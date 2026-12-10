using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LastVoteRequiresCurrentRequesterButApprovedPositionStillAppliesAfterRevocation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var (requester, approver) = await ActorsAsync(db);
        var roleId = await db.SysRoles.Where(role => role.Code == SysRoleCodes.SuperAdministrator).Select(role => role.Id).SingleAsync();
        var editGrant = new SysRoleResourcePermission { SysRoleId = roleId, PermissionKey = PositionPermissions.UpdateAttributes };
        db.AddRange(editGrant, new SysRoleResourcePermission { SysRoleId = roleId, PermissionKey = PositionPermissions.Read },
            Policy(nameof(Position), ExecutionOperationTypes.UpdateAttributes, approver));
        await db.SaveChangesAsync();

        var actor = new Actor(requester);
        var models = new PositionLaborRoleModelService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, actor), new AccessImpactPopulationQuery(db), null!,
            new ResourcePermissionEvaluator(db, actor));
        var original = (await models.GetAsync(seed.Position.PublicId))!;
        await models.SaveAsync(seed.Position.PublicId, PutPositionLaborRoleModelRequest.From(original).ToSaveRequest() with
        {
            Description = "Descripción aprobable", Reason = "Actualizar descripción"
        });
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync(flow => flow.SourceId == task.PublicId);
        using (var payload = JsonDocument.Parse(task.PayloadJson))
            Assert.Equal(new[] { PositionPermissions.Read, PositionPermissions.UpdateAttributes },
                payload.RootElement.GetProperty(ResourcePermissionApprovalGuard.PayloadProperty).Deserialize<string[]>());

        db.Remove(editGrant);
        await db.SaveChangesAsync();
        var approval = new AccessChangeApprovalDecisionRequest("Revisado", flow.PublicId);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
            new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId, approval));
        await using var verifier = fixture.CreateContext();
        Assert.Empty(await verifier.ApprovalWorkflowDecisions.AsNoTracking().ToArrayAsync());
        Assert.Equal("Pending", (await verifier.ApprovalWorkflows.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(original.Description, (await verifier.Positions.AsNoTracking().SingleAsync()).Description);

        db.ChangeTracker.Clear();
        db.Add(new SysRoleResourcePermission { SysRoleId = roleId, PermissionKey = PositionPermissions.UpdateAttributes });
        await db.SaveChangesAsync();
        var accepted = await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId, approval);
        Assert.Equal(UseCaseHttpStatus.Ok, accepted.Status);
        db.Remove(await db.SysRoleResourcePermissions.SingleAsync(grant =>
            grant.SysRoleId == roleId && grant.PermissionKey == PositionPermissions.UpdateAttributes));
        await db.SaveChangesAsync();

        await RunAsync(db, await db.ExecutionQueueItems.SingleAsync());
        await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
        Assert.Equal("Descripción aprobable", (await verifier.Positions.AsNoTracking().SingleAsync()).Description);
        Assert.Equal("Approved", (await verifier.ApprovalWorkflows.AsNoTracking().SingleAsync()).Status);
        Assert.Equal(requester.Id, (await verifier.ExecutionQueueItems.AsNoTracking().SingleAsync()).RequestedBySysUserId);
        Assert.NotNull((await verifier.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
    }
}
