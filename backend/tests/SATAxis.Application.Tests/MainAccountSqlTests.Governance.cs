using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class MainAccountSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task MainAccountCannotApplyWithoutItsApprovalAndAppliesAfterTheFinalDecision()
        => VerifyMainAccountApprovalAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task MainAccountCannotApplyAfterItsApprovalWasRejected()
        => VerifyMainAccountApprovalAsync(true);

    private static async Task VerifyMainAccountApprovalAsync(bool reject)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedApprovalAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new ApprovalActor(requester));
        var service = new MainAccountService(db, tasks, PartialUpdateSqlFixture.Audit(db));
        var source = await service.ReadAsync(ids.Person);
        var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.Second);
        var response = await service.ChangeAsync(ids.Person, new ChangeMainAccountRequest
        {
            AccountId = ids.Second, IsMainAccount = true, RowVersion = account.RowVersion,
            CurrentMainAccountId = source.AccountId, CurrentMainAccountRevision = source.IdentityRevision,
            OperationReason = "Cambiar la selección principal con aprobación"
        });
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var taskId = task.Id;
        var publicTaskId = task.PublicId;
        var flowId = (await db.ApprovalWorkflows.SingleAsync()).PublicId;
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(account.Id, taskId));
        Assert.Contains("flujos estén aprobados", error.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(ids.First, (await db.Accounts.SingleAsync(x => x.IsMainAccount)).PublicId);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);

        task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new ApprovalActor(approver));
        var decision = reject
            ? await decisions.RejectAsync(publicTaskId, new("Selección rechazada", flowId))
            : await decisions.ApproveAsync(publicTaskId, new("Selección aprobada", flowId));
        Assert.Equal(UseCaseHttpStatus.Ok, decision.Status);
        if (!reject)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApplyNowAsync(new([publicTaskId]))).Status);
            Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        }
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (reject)
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(account.Id, taskId));
        else
        {
            await service.ApplyAsync(account.Id, taskId);
            await service.ApplyAsync(account.Id, taskId);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(reject ? ids.First : ids.Second, (await verify.Accounts.SingleAsync(x => x.IsMainAccount)).PublicId);
        Assert.Equal(!reject, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        Assert.Single(await verify.ApprovalWorkflowDecisions.ToArrayAsync());
        Assert.Equal(reject ? "Rejected" : "Approved", (await verify.ApprovalWorkflows.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MainAccountApplicationAllowsHeartbeatAndProgressBeforeItsTransactionCommits()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        const string worker = "Worker de prueba de Cuenta principal";
        long taskId;
        long accountId;
        await using (var seed = fixture.CreateContext())
        {
            Assert.Equal(UseCaseHttpStatus.Created, (await Request(seed, ids.Person, ids.Second, true)).Status);
            var task = await seed.ExecutionQueueItems.SingleAsync();
            task.Status = ExecutionQueueStatuses.Running;
            task.LockedByWorkerName = worker;
            task.StartedAt = DateTimeOffset.UtcNow;
            task.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await seed.SaveChangesAsync();
            taskId = task.Id;
            accountId = await seed.Accounts.Where(x => x.PublicId == ids.Second).Select(x => x.Id).SingleAsync();
        }
        await using (var business = fixture.CreateContext())
            await SataxisEfTransaction.ExecuteAsync(business, async ct =>
            {
                await Service(business).ApplyAsync(accountId, taskId, ct);
                Assert.NotNull(business.Database.CurrentTransaction);
                await using var runtime = fixture.CreateContext();
                var queue = new ExecutionQueueService(runtime);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), timeout.Token);
                var progress = await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10),
                    new(80, 1, 1, "Selección principal aplicada"), timeout.Token);
                Assert.Equal(80, progress!.ProgressPercent);
            }, isolationLevel: System.Data.IsolationLevel.Serializable);
        await using var verify = fixture.CreateContext();
        Assert.Equal(ids.Second, (await verify.Accounts.SingleAsync(x => x.IsMainAccount)).PublicId);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(80, (await verify.ExecutionQueueItems.SingleAsync()).ProgressPercent);
    }

    private static async Task<(SysUser Requester, SysUser Approver)> SeedApprovalAsync(SataxisDbContext db)
    {
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid", DisplayName = "Aprobador", IsActive = true };
        db.AddRange(role, requester, approver);
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "CUENTA", Name = "Cambiar Cuenta principal", EntityType = nameof(Account),
            OperationType = ExecutionOperationTypes.UpdateMainAccount, ExecutionMode = "Governed", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }]
        });
        await db.SaveChangesAsync();
        return (requester, approver);
    }

    private sealed class ApprovalActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de aprobación de Cuenta principal";
        public string CorrelationId => "cuenta-principal";
        public string RequestPath => "/api/accesschangetasks";
        public string HttpMethod => "POST";
    }
}
