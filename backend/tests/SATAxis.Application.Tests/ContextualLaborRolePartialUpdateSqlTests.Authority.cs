using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ContextualLaborRolePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ContextualRunningTaskCannotApplyBeforeItsOwnApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "solicita", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprueba", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(requester, approver, role); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id },
            new ActionGovernancePolicy { Code = "CONTEXTUAL", Name = "Revisión contextual", EntityType = nameof(OrganizationUnit),
                OperationType = ExecutionOperationTypes.RemoveContextualLaborRole, ExecutionMode = ActionExecutionModes.Governed,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var model = new OrganizationUnitPositionLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new ContextualActor(requester)), null!);
        await model.SyncLaborRolesAsync(seed.PublicId, new([]) { RowVersion = seed.Version, OperationReason = "Revisión contextual" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        var requirement = Assert.Single(ModelChangeApprovalRequirements.Read(task.PayloadJson)
            .Where(value => value.RequiredApprovalCount > 0));
        Assert.Equal(nameof(OrganizationUnit), requirement.EntityType);
        Assert.Equal(ExecutionOperationTypes.RemoveContextualLaborRole, requirement.OperationType);
        Assert.Equal(1, requirement.RequiredApprovalCount);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyLaborRoleChangeByInternalIdAsync(seed.Id, after, task.Id));
        Assert.Single(await db.OrganizationUnitPositionLaborRoles.AsNoTracking().ToArrayAsync());
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new ContextualActor(approver)).ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.ApplyLaborRoleChangeByInternalIdAsync(seed.Id, after, task.Id)).Status);
        await using var verify = fixture.CreateContext(); Assert.Empty(await verify.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ContextualRoleDefinitionChangesInvalidateTheApprovedSelection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); await Service(db).SyncLaborRolesAsync(seed.PublicId, new([]) { RowVersion = seed.Version });
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        await using (var concurrent = fixture.CreateContext()) { (await concurrent.LaborRoles.SingleAsync()).Status = "Inactive"; await concurrent.SaveChangesAsync(); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).ApplyLaborRoleChangeByInternalIdAsync(seed.Id, after, task.Id));
        await using var verify = fixture.CreateContext(); Assert.Single(await verify.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ContextualDescriptiveRoleChangeKeepsTheApprovedSelection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var model = Service(db);
        await model.SyncLaborRolesAsync(seed.PublicId, new([]) { RowVersion = seed.Version });
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        await using (var concurrent = fixture.CreateContext())
        {
            (await concurrent.LaborRoles.SingleAsync()).Name = "Nombre corregido"; await concurrent.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.ApplyLaborRoleChangeByInternalIdAsync(seed.Id, after, task.Id)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.ApplyLaborRoleChangeByInternalIdAsync(seed.Id, after, task.Id)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        Assert.True((await verify.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.Equal("Nombre corregido", (await verify.LaborRoles.SingleAsync()).Name);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "ApplyUpdate"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ContextualPendingProposalCannotBeReplacedByAnotherSelection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var model = Service(db);
        await model.SyncLaborRolesAsync(seed.PublicId, new([]) { RowVersion = seed.Version });
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SyncLaborRolesAsync(seed.PublicId, new([seed.RoleId]) { RowVersion = seed.Version }));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Single(await db.OrganizationUnitPositionLaborRoles.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ContextualApplicationAllowsHeartbeatAndProgressBeforeTheBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture); long taskId;
        const string worker = "Worker de Roles contextuales";
        await using (var setup = fixture.CreateContext())
        {
            await Service(setup).SyncLaborRolesAsync(seed.PublicId, new([]) { RowVersion = seed.Version });
            var task = await setup.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
            task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await setup.SaveChangesAsync(); taskId = task.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            var after = (await business.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(business).ApplyLaborRoleChangeByInternalIdAsync(seed.Id, after, taskId, ct)).Status);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), new(80, 1, 1, "Roles aplicados"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    private sealed class ContextualActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL contextual"; public string CorrelationId => "contextual";
        public string RequestPath => "/api/organizationunitpositions"; public string HttpMethod => "PUT";
    }
}
