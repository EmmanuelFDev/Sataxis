using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class GovernedProcessRetirementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task ProcessRetirementNotifiesItsApproverAndKeepsTheExactDecision(bool campaign, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, campaign); Assert.Equal(UseCaseHttpStatus.Created, (await DeleteAsync(db, seed.Entity, seed.Requester)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(seed.Entity.GetType().Name, task.EntityType); Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, seed.Approver.Id, task.PublicId, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, seed.Entity, seed.Requester, task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId, new("Retiro aprobado", flow.PublicId))
            : await decisions.RejectAsync(task.PublicId, new("Conservar el proceso", flow.PublicId))).Status);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) Assert.Equal(UseCaseHttpStatus.Ok, (await DeleteAsync(db, seed.Entity, seed.Requester, task.Id)).Status);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(db, seed.Entity, seed.Requester, task.Id));
        await using var verify = fixture.CreateContext(); var saved = await ReadAsync(verify, campaign, seed.Entity.Id);
        Assert.Equal(approve, saved.IsDeleted); Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        Assert.Equal(approve ? 1 : 0, await verify.AuditLogs.CountAsync(x => x.Action == "Delete"));
        if (!approve) return;
        var version = saved.RowVersion.ToArray(); await DeleteAsync(db, seed.Entity, seed.Requester, task.Id);
        await using var replay = fixture.CreateContext(); Assert.Equal(version, (await ReadAsync(replay, campaign, seed.Entity.Id)).RowVersion);
        Assert.Equal(1, await replay.AuditLogs.CountAsync(x => x.Action == "Delete"));
    }
}
