using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Fact]
    public async Task ConcurrentApprovalOfSameAccessObligationReturnsConflictAndKeepsOneVote()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var approver = new SysUser { Username = "aprobador-acceso", Email = "acceso@example.invalid", IsActive = true };
        var policy = new AccessGovernancePolicy
        {
            Code = "ACCESO-CONCURRENTE", Name = "Aprobación de acceso", Status = "Active",
            RequiredApprovalCount = 1,
            ApprovalLevels = [new() { Approvers = [new() { UserId = approver.PublicId }], DecisionMode = ApprovalDecisionModes.Any }]
        };
        var task = new AccessRemediationTask
        {
            TaskNumber = "ACCESO-CONCURRENTE", Status = AccessRemediationStatuses.PendingApproval,
            RemediationType = "GovernedPermissionGrant", RecommendedAction = "Grant",
            RequiredApprovalCount = 1, GovernancePolicyIds = policy.PublicId.ToString(),
            Justification = "Motivo de la operación de prueba."
        };
        ApprovalWorkflow workflow;
        await using (var setup = fixture.CreateContext())
        {
            var role = new SysRole { Code = "APROBADOR_ACCESO", Name = "Aprobador de acceso", IsActive = true };
            setup.AddRange(approver, role);
            await setup.SaveChangesAsync();
            setup.AddRange(policy, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
            await setup.SaveChangesAsync();
            setup.Add(task);
            await setup.SaveChangesAsync();
            workflow = await setup.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        }

        var obligation = Assert.Single(workflow.Resolution!.Obligations);
        var version = Convert.ToBase64String(workflow.RowVersion);
        var actor = new RequesterActor(approver);
        Task<AccessRemediationTask?> ApproveAsync(SataxisDbContext db, CancellationToken ct) =>
            new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, actor)
                .ApproveAsync(task.PublicId, "Aprobación de prueba", ct, workflow.PublicId, 1, obligation.Id, workflow.ReportCycleId, version);

        var competingVote = new CompetingApprovalInterceptor(async ct =>
        {
            await using var winner = fixture.CreateContext();
            Assert.Equal(AccessRemediationStatuses.Approved, (await ApproveAsync(winner, ct))!.Status);
        });
        await using var stale = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(competingVote).Options);
        DbUpdateConcurrencyException conflict;
        using (new NotificationPublicationScope())
            conflict = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => ApproveAsync(stale, default));
        Assert.IsType<DbUpdateException>(conflict.InnerException);
        Assert.Equal(2601, Assert.IsType<SqlException>(conflict.GetBaseException()).Number);

        await using var check = fixture.CreateContext();
        var saved = await check.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        Assert.Equal(AccessRemediationStatuses.Approved, saved.Status);
        Assert.Equal(1, saved.ApprovalCount);
        var approval = await check.AccessRemediationApprovals.SingleAsync(x => x.AccessRemediationTaskId == task.Id);
        var decision = await check.ApprovalWorkflowDecisions.SingleAsync(x => x.ApprovalWorkflowId == workflow.Id);
        Assert.Equal(obligation.Id, approval.ObligationId);
        Assert.Equal(obligation.Id, decision.ObligationId);
        Assert.Equal("Approved", decision.Decision);
    }

    private sealed class CompetingApprovalInterceptor(Func<CancellationToken, Task> approve) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<AccessRemediationApproval>().Any(x => x.State == EntityState.Added))
                await approve(cancellationToken);
            return result;
        }
    }
}
