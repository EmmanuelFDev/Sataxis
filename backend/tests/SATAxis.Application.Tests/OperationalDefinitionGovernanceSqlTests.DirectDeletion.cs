using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalDefinitionGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeDeletionReportAndSchedule()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var seed = await SeedAsync(db);
        var job = await Jobs(db, seed).DeleteLocalScheduledJobAsync(seed.Job.PublicId, "Retiro de proceso", Guid.NewGuid(), default);
        var report = await Reports(db, seed).DeleteLocalReportDefinitionAsync(seed.Report.PublicId, "Retiro de reporte", Guid.NewGuid(), default);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver), audit: audit);
        foreach (var result in new[] { job, report })
        {
            var task = Assert.IsType<AccessChangeTaskDto>(result.Value);
            Assert.Equal("PendingApproval", task.ApplicationStatus);
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
            var approved = await decisions.ApproveAsync(task.Id, new("Revisado", flow.PublicId));
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(approved.Value).ApplicationStatus);
        }
        Assert.True(await db.ReportDefinitions.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => x.Id == seed.Report.Id && x.IsDeleted));
        Assert.True(await db.ScheduledJobs.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => x.Id == seed.Job.Id && x.IsDeleted));
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        Assert.All(await verify.ModelChangeRequests.Include(x => x.Snapshot).ToArrayAsync(), request =>
        {
            Assert.Equal("Applied", request.Status);
            Assert.NotNull(request.Snapshot.EffectiveJson);
            Assert.Null(request.Snapshot.ApplicationCheckpointJson);
        });
    }
}
