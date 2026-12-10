using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public async Task ExistingInactiveDefinitionUsesActivationPolicyAndOnlyAppliesAnApprovedRequest(bool job, bool approve)
        => await VerifyStateChangeAsync(job, true, approve);

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public async Task ExistingActiveDefinitionUsesDeactivationPolicyAndOnlyAppliesAnApprovedRequest(bool job, bool approve)
        => await VerifyStateChangeAsync(job, false, approve);

    private static async Task VerifyStateChangeAsync(bool job, bool active, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        seed.Job.IsEnabled = !active;
        seed.Report.IsActive = !active;
        await db.SaveChangesAsync();
        var result = job
            ? await Jobs(db, seed).UpdateConfigurationAsync(seed.Job.PublicId,
                Changed(PutScheduledJobRequest.From(seed.Job), "isEnabled", active))
            : await Reports(db, seed).SaveDefinitionAsync(seed.Report.PublicId,
                Changed(PutReportDefinitionRequest.From(seed.Report), "isActive", active));
        Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(active ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate, task.OperationType);
        Assert.Equal(job ? nameof(ScheduledJob) : nameof(ReportDefinition), task.EntityType);
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Single(await db.UserNotifications.Where(x => x.RecipientSysUserId == seed.Approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.ApprovalWorkflowId == flow.PublicId).ToArrayAsync());
        Assert.Equal(!active, job ? (await db.ScheduledJobs.AsNoTracking().SingleAsync()).IsEnabled
            : (await db.ReportDefinitions.AsNoTracking().SingleAsync()).IsActive);
        await RunningAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, task, job));
        db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync();
        if (approve)
        {
            await ApproveAsync(db, seed, task);
            await ApplyAsync(db, seed, task, job);
        }
        else
        {
            task.Status = ExecutionQueueStatuses.Paused;
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(seed.Approver))
                .RejectAsync(task.PublicId, new("Se conserva el estado de la definición", flow.PublicId))).Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, task, job));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve ? active : !active, job ? (await verify.ScheduledJobs.SingleAsync()).IsEnabled
            : (await verify.ReportDefinitions.SingleAsync()).IsActive);
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
    }
}
