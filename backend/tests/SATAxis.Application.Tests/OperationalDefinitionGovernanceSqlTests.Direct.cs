using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalDefinitionGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeReportAndScheduleKeepIndependentApprovalsWithoutRunningThem()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var job = await Jobs(db, seed).SaveLocalDefinitionAsync(seed.Job.PublicId,
            Changed(Changed(PutScheduledJobRequest.From(seed.Job), "name", "Nuevo proceso"), "isEnabled", false),
            Guid.NewGuid(), default);
        var report = await Reports(db, seed).SaveLocalDefinitionAsync(seed.Report.PublicId,
            Changed(Changed(PutReportDefinitionRequest.From(seed.Report), "name", "Nuevo reporte"), "isActive", false),
            Guid.NewGuid(), default);
        var jobTask = Assert.IsType<ScheduledJobResponse>(job.Value).GovernedTask!;
        var reportTask = Assert.IsType<ReportDefinitionResponse>(report.Value).GovernedTask!;
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver), audit: PartialUpdateSqlFixture.Audit(db));
        foreach (var task in new[] { jobTask, reportTask })
        {
            var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.Id).OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, flows.Length);
            var first = await decisions.ApproveAsync(task.Id, new("Primera", flows[0].PublicId));
            Assert.Equal("PendingApproval", Assert.IsType<AccessChangeTaskDto>(first.Value).ApplicationStatus);
            var second = await decisions.ApproveAsync(task.Id, new("Segunda", flows[1].PublicId));
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(second.Value).ApplicationStatus);
        }
        await using var verify = fixture.CreateContext();
        var appliedJob = await verify.ScheduledJobs.SingleAsync(x => x.Id == seed.Job.Id);
        var appliedReport = await verify.ReportDefinitions.SingleAsync(x => x.Id == seed.Report.Id);
        Assert.Equal("Nuevo proceso", appliedJob.Name);
        Assert.False(appliedJob.IsEnabled);
        Assert.Null(appliedJob.NextRunAt);
        Assert.Equal("Nuevo reporte", appliedReport.Name);
        Assert.False(appliedReport.IsActive);
        Assert.Equal(2, await verify.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
