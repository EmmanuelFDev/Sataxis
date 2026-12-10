using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class GovernedProcessRetirementSqlTests(ITestOutputHelper output)
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MatrixAndCampaignRetirementsRequireApprovedAuthorityVersionAndLeaveWorkerProgressFree(bool campaign, bool stale)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, campaign);
        var requested = await DeleteAsync(db, seed.Entity, seed.Requester);
        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(snapshot.ApplicationCheckpointJson);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, seed.Entity, seed.Requester, task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        seed.Entity = await ReadAsync(db, campaign, seed.Entity.Id);
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(seed.Approver))
            .ApproveAsync(task.PublicId, new("Aprobación de la baja"))).Status);
        if (stale)
        {
            if (seed.Entity is SecurityMatrix matrix) matrix.Name += " concurrente";
            else ((CertificationCampaign)seed.Entity).Name += " concurrente";
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => DeleteAsync(db, seed.Entity, seed.Requester, task.Id));
            await using var staleDb = fixture.CreateContext();
            Assert.False((await ReadAsync(staleDb, campaign, seed.Entity.Id)).IsDeleted);
            Assert.Null((await staleDb.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            return;
        }
        var version = seed.Entity.RowVersion.ToArray();
        foreach (var status in new[] { ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Failed, ExecutionQueueStatuses.Cancelled, ExecutionQueueStatuses.Rejected,
            ExecutionQueueStatuses.Completed })
        {
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            task.Status = status; await db.SaveChangesAsync();
            Assert.Equal(status, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == task.Id)).Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, seed.Entity, seed.Requester, task.Id));
            var current = await ReadAsync(db, campaign, seed.Entity.Id);
            Assert.False(current.IsDeleted); Assert.Equal(version, current.RowVersion);
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        task.Status = ExecutionQueueStatuses.Running; var job = task.JobType;
        task.JobType = "Comando ajeno"; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, seed.Entity, seed.Requester, task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        task.JobType = job; task.EntityId = seed.Entity.Id + 100; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, seed.Entity, seed.Requester, task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        task.EntityId = seed.Entity.Id; task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(seed.Requester))
            .ApplyNowAsync(new([task.PublicId]))).Status);
        const string worker = "prueba-retiro-proceso";
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync(worker, TimeSpan.FromMinutes(5));
        Assert.NotNull(claimed); Assert.Equal(task.Id, claimed.Id);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await DeleteAsync(db, seed.Entity, seed.Requester, task.Id)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await DeleteAsync(db, seed.Entity, seed.Requester, task.Id)).Status);
            await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var progress = new ExecutionQueueService(progressDb);
            await progress.HeartbeatByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(5), timeout.Token);
            Assert.NotNull(await progress.UpdateOwnedProgressByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(5),
                new(67, 0, 1, "Retiro aplicado todavía sin commit", "retiro"), timeout.Token));
            return true;
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Retiro {seed.Entity.GetType().Name}, con heartbeat/progreso antes del commit: {elapsed.ElapsedMilliseconds} ms.");
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        await db.Entry(task).ReloadAsync(); Assert.Equal(67, task.ProgressPercent);
        await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(task.Id, worker, new(true));
        await using var verify = fixture.CreateContext();
        Assert.True((await ReadAsync(verify, campaign, seed.Entity.Id)).IsDeleted);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete"));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingProcessProposalBlocksImmediatePolicyAndAnotherRetirement(bool campaign)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, campaign);
        Assert.Equal(UseCaseHttpStatus.Created, (await DeleteAsync(db, seed.Entity, seed.Requester)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var policy = await db.ActionGovernancePolicies.SingleAsync();
        policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
        await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync();
        seed.Entity = await ReadAsync(db, campaign, seed.Entity.Id);
        var version = seed.Entity.RowVersion.ToArray();
        Assert.Equal(ActionExecutionModes.Governed, await new AccessChangeTaskApplicationService(db, new Actor(seed.Requester))
            .ResolveActionExecutionModeAsync(seed.Entity.GetType().Name, ExecutionOperationTypes.Delete));
        foreach (var status in new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed })
        {
            task.Status = status; await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Conflict, (await DeleteAsync(db, seed.Entity, seed.Requester)).Status);
            Assert.False(seed.Entity.IsDeleted); Assert.Equal(version, seed.Entity.RowVersion);
            Assert.Equal(1, await db.ExecutionQueueItems.CountAsync());
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
    }

    private static async Task<(PublicEntity Entity, SysUser Requester, SysUser Approver)> SeedAsync(SataxisDbContext db, bool campaign)
    {
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.test", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.test", DisplayName = "Aprobador", IsActive = true };
        db.AddRange(role, requester, approver); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysRoleId = role.Id, SysUserId = requester.Id }, new SysUserRole { SysRoleId = role.Id, SysUserId = approver.Id });
        PublicEntity entity;
        if (campaign) entity = new CertificationCampaign { Code = "CAMPANA", Name = "Campaña de prueba", Type = "ByManager",
            Status = CertificationCampaignStatuses.Draft, Schedule = "Draft", ScopeJson = "{}" };
        else
        {
            var group = new MatrixGroup { Code = "GRUPO", Name = "Grupo de prueba" }; db.Add(group); await db.SaveChangesAsync();
            entity = new SecurityMatrix { MatrixGroupId = group.Id, Code = "MATRIZ", Name = "Matriz de prueba",
                MatrixType = "ByUser", Status = SecurityMatrixStatuses.Draft };
        }
        db.Add(entity);
        db.Add(new ActionGovernancePolicy { Code = "RETIRO", Name = "Aprobación del retiro", EntityType = entity.GetType().Name,
            OperationType = ExecutionOperationTypes.Delete, ExecutionMode = ActionExecutionModes.Governed,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync(); return (entity, requester, approver);
    }

    private static Task<PublicEntity> ReadAsync(SataxisDbContext db, bool campaign, long id)
        => campaign ? ReadCampaignAsync(db, id) : ReadMatrixAsync(db, id);
    private static async Task<PublicEntity> ReadCampaignAsync(SataxisDbContext db, long id)
        => await db.CertificationCampaigns.IgnoreQueryFilters().SingleAsync(x => x.Id == id);
    private static async Task<PublicEntity> ReadMatrixAsync(SataxisDbContext db, long id)
        => await db.SecurityMatrices.IgnoreQueryFilters().SingleAsync(x => x.Id == id);

    private static Task<UseCaseResponse> DeleteAsync(SataxisDbContext db, PublicEntity entity, SysUser user, long? taskId = null)
    {
        var actor = new Actor(user); var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor);
        if (entity is SecurityMatrix)
        {
            var service = new SecurityMatrixService(db, actor, audit, new MatrixPublicBoundaryService(db), tasks);
            return taskId.HasValue ? service.ApplyDeleteMatrixByInternalIdAsync(entity.Id, taskId.Value)
                : service.DeleteMatrixAsync(entity.PublicId, operationReason: "Retirar la Matriz de prueba.");
        }
        var campaigns = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(), audit, null!, null!, actor, tasks: tasks);
        return taskId.HasValue ? campaigns.ApplyDeleteCampaignByInternalIdAsync(entity.Id, taskId.Value)
            : campaigns.DeleteCampaignAsync(entity.PublicId, operationReason: "Retirar la Campaña de prueba.");
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de retiro gobernado";
        public string CorrelationId => "retiro-proceso";
        public string RequestPath => "/tests/retiros";
        public string HttpMethod => "POST";
    }
}
