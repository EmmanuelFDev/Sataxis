using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    private static ExecutionQueueItem ModelReferenceJob() => new()
    {
        JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, EntityType = nameof(Person), EntityId = 100,
        OperationType = ExecutionOperationTypes.UpdateAttributes, RequestSource = "SATAxis.AccessChange",
        Status = ExecutionQueueStatuses.Paused
    };

    [Fact]
    public async Task OperationalTaskReferencesPreferTheOwnProposalAndUseExplicitOriginsForAuxiliaries()
    {
        await using var db = CreateDatabase();
        var root = ModelReferenceJob(); db.Add(root); await db.SaveChangesAsync();
        var own = ModelReferenceJob(); own.ParentExecutionQueueItemId = root.Id;
        var auxiliary = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id, EntityType = nameof(Person), EntityId = 100 };
        var unrelated = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead,
            EntityType = nameof(Person), EntityId = 100, CorrelationId = root.CorrelationId };
        var reconciliation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile, ParentExecutionQueueItemId = root.Id,
            EntityType = nameof(Person), EntityId = 100 };
        db.AddRange(own, auxiliary, unrelated, reconciliation); await db.SaveChangesAsync();
        var refs = await ExecutionQueueTaskReferenceQuery.ReadAsync(db, [root.PublicId, own.PublicId, auxiliary.PublicId, unrelated.PublicId, reconciliation.PublicId], default);
        Assert.Equal(new(root.PublicId, ExecutionQueueTaskKind.ModelChange, false), refs[root.PublicId]);
        Assert.Equal(new(own.PublicId, ExecutionQueueTaskKind.ModelChange, false), refs[own.PublicId]);
        Assert.Equal(new(root.PublicId, ExecutionQueueTaskKind.ModelChange, true), refs[auxiliary.PublicId]);
        Assert.Equal(new(root.PublicId, ExecutionQueueTaskKind.ModelChange, true), refs[reconciliation.PublicId]);
        Assert.False(refs.ContainsKey(unrelated.PublicId));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AccessTaskReferencesUseTheRealTaskIdIncludingLegacyAndObservationJobs(bool legacy, bool observation)
    {
        await using var db = CreateDatabase();
        var task = new AccessRemediationTask { TaskNumber = "NAVEGACION", RemediationType = "GovernedPermissionGrant" };
        db.Add(task); await db.SaveChangesAsync();
        var job = new ExecutionQueueItem { JobType = observation ? ExecutionQueueTypes.AccessRemediationObservation : ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = legacy ? "" : nameof(AccessRemediationTask), EntityId = legacy ? null : task.Id,
            PayloadJson = legacy ? JsonSerializer.Serialize(new { remediationTaskId = task.Id }) : "{}" };
        db.Add(job); await db.SaveChangesAsync();
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead, ParentExecutionQueueItemId = job.Id };
        db.Add(child); await db.SaveChangesAsync();
        var refs = await ExecutionQueueTaskReferenceQuery.ReadAsync(db, [job.PublicId, child.PublicId], default);
        Assert.NotEqual(job.PublicId, task.PublicId);
        Assert.Equal(new(task.PublicId, ExecutionQueueTaskKind.AccessRemediation, false), refs[job.PublicId]);
        Assert.Equal(new(task.PublicId, ExecutionQueueTaskKind.AccessRemediation, true), refs[child.PublicId]);
        task.IsDeleted = true; await db.SaveChangesAsync();
        Assert.Empty(await ExecutionQueueTaskReferenceQuery.ReadAsync(db, [job.PublicId, child.PublicId], default));
    }

    [Fact]
    public async Task TaskReferencesDoNotCrossDeletedParentsOrLoopOnCircularAuxiliaryAncestry()
    {
        await using var db = CreateDatabase();
        var root = ModelReferenceJob(); root.IsDeleted = true;
        var first = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead };
        var second = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead };
        db.AddRange(root, first, second); await db.SaveChangesAsync();
        first.ParentExecutionQueueItemId = second.Id; second.ParentExecutionQueueItemId = first.Id;
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead, ParentExecutionQueueItemId = root.Id };
        db.Add(child); await db.SaveChangesAsync();
        Assert.Empty(await ExecutionQueueTaskReferenceQuery.ReadAsync(db, [first.PublicId, child.PublicId], default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DetailTaskLinksRespectCurrentReadPermissionForTheJobAndItsBlockers(bool allowed)
    {
        await using var db = CreateDatabase();
        var user = new SysUser { Username = "navegacion", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddInitialRoleGrants(role);
        var predecessor = ModelReferenceJob(); db.AddRange(user, role, predecessor); await db.SaveChangesAsync();
        if (allowed) { db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync(); }
        var successor = ModelReferenceJob(); successor.Status = ExecutionQueueStatuses.Queued;
        successor.PredecessorExecutionQueueItemId = predecessor.Id;
        successor.WaitingForExecutionQueueItemId = predecessor.Id; successor.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.PredecessorPending;
        db.Add(successor); await db.SaveChangesAsync();
        var dto = await new ExecutionQueueService(db, new TaskReferenceActor(user)).GetAsync(successor.PublicId);
        Assert.NotNull(dto);
        if (allowed)
        {
            Assert.Equal(successor.PublicId, dto.OperationalTask!.Id);
            Assert.Equal(predecessor.PublicId, dto.PredecessorOperationalTask!.Id);
            Assert.Equal(predecessor.PublicId, dto.BlockingOperationalTask!.Id);
            Assert.Equal(predecessor.PublicId, Assert.Single(dto.BlockingChain).OperationalTask!.Id);
            Assert.Equal("ModelChange", JsonSerializer.SerializeToElement(dto.OperationalTask).GetProperty("Kind").GetString());
        }
        else
        {
            Assert.Null(dto.OperationalTask); Assert.Null(dto.PredecessorOperationalTask); Assert.Null(dto.BlockingOperationalTask);
            Assert.All(dto.BlockingChain, blocker => Assert.Null(blocker.OperationalTask));
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ModelTaskExposesOnlyTheActualBlockingTaskWithCurrentReadPermission(bool allowed, bool auxiliary)
    {
        await using var db = CreateDatabase();
        var user = new SysUser { Username = "gestor-bloqueo", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddInitialRoleGrants(role);
        var root = ModelReferenceJob(); db.AddRange(user, role, root); await db.SaveChangesAsync();
        if (allowed) { db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync(); }
        var blocker = auxiliary ? new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead,
            ParentExecutionQueueItemId = root.Id } : root;
        if (auxiliary) { db.Add(blocker); await db.SaveChangesAsync(); }
        var blocked = ModelReferenceJob(); blocked.Status = ExecutionQueueStatuses.Queued;
        blocked.WaitingForExecutionQueueItemId = blocker.Id;
        db.Add(blocked); await db.SaveChangesAsync();
        var dto = await new AccessChangeTaskApplicationService(db, new TaskReferenceActor(user)).GetByIdAsync(blocked.PublicId);
        Assert.NotNull(dto);
        Assert.Equal(blocker.PublicId, dto.WaitingForExecutionQueueItemId);
        if (allowed && !auxiliary) Assert.Equal(new(root.PublicId, ExecutionQueueTaskKind.ModelChange, false), dto.BlockingOperationalTask);
        else Assert.Null(dto.BlockingOperationalTask);
    }

    private sealed record TaskReferenceActor(SysUser User) : ICurrentSysUserService
    {
        public long? SysUserId => User.Id;
        public Guid? SysUserPublicId => User.PublicId;
        public string Username => User.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => ""; public string UserAgent => ""; public string CorrelationId => "";
        public string RequestPath => ""; public string HttpMethod => "";
    }
}
