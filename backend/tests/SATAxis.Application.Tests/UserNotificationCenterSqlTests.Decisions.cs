using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OldLevelCannotDecideTheNewLevelAndDetailExplainsThePreviousVote()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var group = new SysGroup { Code = "BOTH", Name = "Ambos niveles", IsActive = true };
        db.Add(group); await db.SaveChangesAsync();
        db.SysUserGroups.AddRange(users.Select(user => new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id }));
        await db.SaveChangesAsync();
        var queue = ScopedQueue(nameof(Position), ExecutionOperationTypes.UpdateAttributes, users[1],
            [new() { GroupId = group.PublicId }, new() { GroupId = group.PublicId }], allowSelfApproval: true);
        db.Add(queue); await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        var firstNotice = await db.UserNotifications.Include(x => x.Occurrence)
            .SingleAsync(x => x.RecipientSysUserId == users[0].Id && x.Occurrence.ApprovalLevel == 1);
        var secondPersonOldNotice = await db.UserNotifications.Include(x => x.Occurrence)
            .SingleAsync(x => x.RecipientSysUserId == users[1].Id && x.Occurrence.ApprovalLevel == 1);
        var service = new ApprovalWorkflowService(db);
        await service.DecideAsync("Model", queue.PublicId, new Actor(users[0]), true, "Primer nivel", default, workflow.PublicId, 1);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.DecideAsync("Model", queue.PublicId,
            new Actor(users[1]), true, "Aviso viejo", default, workflow.PublicId, 1));
        Assert.Single(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        var ownDetail = (await Center(db, users[0]).DetailAsync(firstNotice.PublicId, default))!;
        Assert.False(ownDetail.Notification.CanApprove); Assert.False(ownDetail.Notification.CanReject);
        Assert.Equal("Approved", ownDetail.ApprovalFlow!.CurrentUserDecision);
        var stale = (await Center(db, users[1]).DetailAsync(secondPersonOldNotice.PublicId, default))!;
        Assert.False(stale.Notification.CanApprove); Assert.Contains("nivel", stale.ApprovalFlow!.DecisionBlockReason);
        await service.DecideAsync("Model", queue.PublicId, new Actor(users[1]), true, "Segundo nivel", default, workflow.PublicId, 2);
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
        Assert.False((await service.DecisionStateAsync(workflow, users[1].Id, default)).CanDecide);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReopenedAccessCannotBeApprovedUsingItsPreviousNotificationBinding()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var policy = new AccessGovernancePolicy { Code = "BIND", Name = "Acceso", Status = "Active", RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = users[0].PublicId }] };
        db.Add(policy); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "BIND", Status = "PendingApproval", RemediationType = "Grant",
            CreatedBySysUserId = users[1].Id, RequiredApprovalCount = 1, GovernancePolicyIds = policy.PublicId.ToString("D"),
            Justification = "Motivo registrado antes de aprobar" };
        db.Add(task); await db.SaveChangesAsync();
        var oldFlow = await db.ApprovalWorkflows.SingleAsync();
        var oldNotice = await db.UserNotifications.SingleAsync();
        task.Status = "Cancelled"; await db.SaveChangesAsync();
        await new SATAxis.Infrastructure.Services.AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, new Actor(users[1]))
            .ReopenByInternalIdAsync(task.Id, "Reabrir con el flujo vigente");
        var currentFlow = await db.ApprovalWorkflows.SingleAsync(x => x.IsCurrent);
        Assert.NotEqual(oldFlow.PublicId, currentFlow.PublicId);
        var service = new ApprovalWorkflowService(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DecideAsync("Access", task.PublicId,
            new Actor(users[0]), true, "Aviso anterior", default, oldFlow.PublicId, 1));
        Assert.Empty(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        var detail = (await Center(db, users[0]).DetailAsync(oldNotice.PublicId, default))!;
        Assert.False(detail.Notification.CanApprove); Assert.Equal("Superseded", detail.ApprovalFlow!.Status);
        Assert.Equal("Superseded", detail.Notification.State!.Code);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.DecideAsync("Access", task.PublicId,
            new Actor(users[0]), false, "Nivel incorrecto", default, currentFlow.PublicId, 2));
        Assert.Empty(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        await service.DecideAsync("Access", task.PublicId, new Actor(users[0]), true, "Vigente", default, currentFlow.PublicId, 1);
        await db.SaveChangesAsync();
        Assert.Single(await db.ApprovalWorkflowDecisions.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TerminalSourceCannotAcceptAnotherVoteEvenIfItsFlowStillSaysPending()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var queue = ScopedQueue(nameof(Position), ExecutionOperationTypes.UpdateAttributes, users[1], [new() { UserId = users[0].PublicId }]);
        db.Add(queue); await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        foreach (var status in new[] { "Rejected", "Cancelled", "Running", "Completed", "Failed", "Pending" })
        {
            queue.Status = status;
            var state = await new ApprovalWorkflowService(db).DecisionStateAsync(workflow, users[0].Id, default);
            Assert.False(state.CanDecide); Assert.Contains("pendiente", state.BlockReason);
        }
        Assert.Empty(await db.ApprovalWorkflowDecisions.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryApprovedJobHasComparisonOrExplicitMissingSnapshotAndAccessNeverInventsPhysicalState()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var users = await UsersAsync(db);
        var queue = ScopedQueue(nameof(Position), ExecutionOperationTypes.UpdateAttributes, users[1], [new() { UserId = users[0].PublicId }]);
        db.Add(queue); await db.SaveChangesAsync();
        var absent = await NotificationContextQuery.ForExecutionAsync(db, queue, "", default);
        Assert.Contains("fotografía", Assert.Single(absent.Changes).Before);
        Assert.Equal(NotificationChangePresentations.Comparison, absent.ChangePresentation);
        queue.OperationType = ExecutionOperationTypes.Create;
        var creation = await NotificationContextQuery.ForExecutionAsync(db, queue, "", default);
        Assert.Equal(NotificationChangePresentations.Values, creation.ChangePresentation);
        queue.OperationType = ExecutionOperationTypes.Delete;
        var removal = await NotificationContextQuery.ForExecutionAsync(db, queue, "", default);
        Assert.Equal(NotificationChangePresentations.Removal, removal.ChangePresentation);
        queue.OperationType = ExecutionOperationTypes.UpdateAttributes;
        queue.JobType = "AdditionalGovernedJob";
        db.AccessChangeEntitySnapshots.Add(new() { ExecutionQueueItemId = queue.Id, EntityType = nameof(Position),
            BeforeJson = "{\"Name\":\"Anterior\"}", AfterJson = "{\"Name\":\"Propuesto\"}" });
        await db.SaveChangesAsync();
        var snapshot = await NotificationContextQuery.ForExecutionAsync(db, queue, "", default);
        Assert.Contains(snapshot.Changes, x => x.Before == "Anterior" && x.After == "Propuesto");
        var access = await NotificationContextQuery.ForAccessAsync(db, new() { RemediationType = "GovernedPermissionRevoke", TaskNumber = "COMPARISON" }, default);
        var change = Assert.Single(access.Changes);
        Assert.Contains("no confirmado", change.Before); Assert.Contains("Revocar", change.After);
    }
}
