using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task RoleOnlyProposalUsesAnActualRelationshipOperation(bool adding)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var models = Models(db); var before = (await models.GetAsync(seed.Position.PublicId))!;
        var roles = adding ? new[] { seed.Roles[0].PublicId, seed.Roles[1].PublicId } : Array.Empty<Guid>();
        await models.SaveAsync(seed.Position.PublicId, PutPositionLaborRoleModelRequest.From(before).ToSaveRequest() with
        { LaborRoleIds = roles, Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(adding ? ExecutionOperationTypes.AddLaborRole : ExecutionOperationTypes.RemoveLaborRole, task.OperationType);
        await RunAsync(db, task);
        await models.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext();
        var effective = await final.PositionLaborRoles.Where(x => !x.IsDeleted && x.Status == "Active").Select(x => x.LaborRoleId).ToArrayAsync();
        Assert.Equal(adding ? new[] { seed.Roles[0].Id, seed.Roles[1].Id }.Order() : Enumerable.Empty<long>(), effective.Order());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GeneralRoleReplacementWaitsForItsOwnCreateAndDeletePolicies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var actors = await ActorsAsync(db);
        foreach (var operation in new[] { ExecutionOperationTypes.AddLaborRole, ExecutionOperationTypes.RemoveLaborRole })
            db.Add(new ActionGovernancePolicy { Code = "VINCULO" + operation, Name = "Vínculo " + operation,
                EntityType = nameof(Position), OperationType = operation, Status = GovernancePolicyStatuses.Active,
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = actors.Approver.PublicId }] });
        await db.SaveChangesAsync();
        var task = await ProposeAsync(db, seed, new Actor(actors.Requester));
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        Assert.Contains(flows, x => x.OperationType == nameof(Position) + "/AddLaborRole");
        Assert.Contains(flows, x => x.OperationType == nameof(Position) + "/RemoveLaborRole");
        task.Status = ExecutionQueueStatuses.Paused; task.LockedByWorkerName = ""; task.LockedUntil = null; await db.SaveChangesAsync();
        var approvals = new AccessChangeTaskApplicationService(db, new Actor(actors.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Alta revisada", flows[0].PublicId))).Status);
        await RunAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
        await using (var unchanged = fixture.CreateContext())
            Assert.Equal(seed.Roles[0].Id, (await unchanged.PositionLaborRoles.SingleAsync()).LaborRoleId);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; task.LockedByWorkerName = ""; task.LockedUntil = null; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Retiro revisado", flows[1].PublicId))).Status);
        await RunAsync(db, task); await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext();
        Assert.Equal(seed.Roles[1].Id, (await final.PositionLaborRoles.SingleAsync()).LaborRoleId);
        Assert.Equal(2, await final.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleOnlyRemovalRequiresItsOwnApprovalAndRejectsAStaleDraft()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var actors = await ActorsAsync(db);
        db.Add(Policy(nameof(Position), ExecutionOperationTypes.RemoveLaborRole, actors.Approver));
        await db.SaveChangesAsync();
        var models = Models(db, new Actor(actors.Requester));
        var before = (await models.GetAsync(seed.Position.PublicId))!;
        var removal = PutPositionLaborRoleModelRequest.From(before).ToSaveRequest() with
        { LaborRoleIds = [], Reason = "Retirar el rol por cambio de función" };

        seed.Position.Description = "Edición concurrente";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => models.SaveAsync(seed.Position.PublicId, removal));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());

        var current = (await models.GetAsync(seed.Position.PublicId))!;
        await models.SaveAsync(seed.Position.PublicId, PutPositionLaborRoleModelRequest.From(current).ToSaveRequest() with
        { LaborRoleIds = [], Reason = removal.Reason });
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionOperationTypes.RemoveLaborRole, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        Assert.Equal(nameof(Position) + "/RemoveLaborRole", flow.OperationType);
        Assert.Equal(seed.Roles[0].Id, (await db.PositionLaborRoles.SingleAsync()).LaborRoleId);
        task.Status = ExecutionQueueStatuses.Paused; task.LockedByWorkerName = ""; task.LockedUntil = null;
        await db.SaveChangesAsync();
        var decision = await new AccessChangeTaskApplicationService(db, new Actor(actors.Approver))
            .ApproveAsync(task.PublicId, new("Baja exclusiva revisada", flow.PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, decision.Status);
        await RunAsync(db, task);
        await models.ApplyProposedModelByInternalTaskIdAsync(task.Id);

        await using var final = fixture.CreateContext();
        Assert.Empty(await final.PositionLaborRoles.Where(x => !x.IsDeleted && x.Status == "Active").ToArrayAsync());
        Assert.Single(await final.ApprovalWorkflowDecisions.ToArrayAsync());
        Assert.NotNull((await final.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }
}
