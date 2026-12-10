using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class CostCenterGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeCostCenterKeepsPeopleUntilApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db);
        var approver = data.Approver;
        var result = await Service(db, data).UpdateLocalAsync(data.Type.PublicId, Request(data, "personIds"),
            new(["code", "name", "companyId", "status", "personIds"], []), Guid.NewGuid(), default);
        var task = Assert.IsType<CostCenterResponse>(result.Value).GovernedTask!;
        Assert.Null((await db.Persons.AsNoTracking().SingleAsync()).CostCenterId);
        Assert.Equal("PendingApproval", task.ApplicationStatus);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: PartialUpdateSqlFixture.Audit(db));
        var response = await decisions.ApproveAsync(task.Id, new("Aprobado", flow.PublicId));
        Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(response.Value).ApplicationStatus);
        await using var verify = fixture.CreateContext();
        Assert.Equal(data.Type.Id, (await verify.Persons.SingleAsync()).CostCenterId);
        Assert.Single(await verify.ModelChangeAttempts.Where(x => x.Result == "Applied").ToListAsync());
        Assert.Single(await verify.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(task.Id)).ToListAsync());
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
