using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("sapwritebeforehold", 0, true)]
    [InlineData("sapwritehold", 1, true)]
    [InlineData("sapwriteafterhold", 1, false)]
    public async Task SapProtectsTheTargetThroughoutTheCall(string phase, int attempts, bool present)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, false, phase);
        await using var worker = fixture.CreateContext();

        async Task EditAsync(long permissionId)
        {
            await using var check = fixture.CreateContext();
            await check.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await check.Database.BeginTransactionAsync();
                await ModelChangeAdmissionGuard.RequireWriteAsync(check, nameof(TechnicalPermission), permissionId, default);
                await tx.RollbackAsync();
            });
        }

        var running = SapService(worker).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        try
        {
            await target.WaitUntilEnteredAsync();
            Assert.Equal(attempts, target.Attempts);
            Assert.Equal(present, target.Roles.Any(x => x.RoleName == "Z_OBJETIVO"));
            var error = await Assert.ThrowsAsync<ResourceVersionConflictException>(() => EditAsync(seed.AccessId));
            Assert.Equal("DestinationVerification", error.ConflictCause);
            await EditAsync(seed.AccessId + 100);
        }
        finally { target.Release(); }
        Assert.Equal("Verified", (await running)!.Status);
        await new ExecutionQueueService(worker).CompleteOwnedByInternalIdAsync(seed.QueueId, "worker-prueba", new(true));
        await EditAsync(seed.AccessId);
        Assert.Equal(1, target.Attempts);
        Assert.DoesNotContain(target.Roles, x => x.RoleName == "Z_OBJETIVO");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapRecoveryReleasesOnlyTheProvenDestinationAndKeepsTheFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await PrepareSapUncertainAsync(fixture, target);
        await using var db = fixture.CreateContext();
        var original = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        var claimed = await QueueAndClaimSapRecoveryAsync(db, seed);
        Assert.Equal(seed.QueueId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == claimed.Id)).ParentExecutionQueueItemId);

        async Task Edit()
        {
            await using var check = fixture.CreateContext();
            await check.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await check.Database.BeginTransactionAsync();
                await ModelChangeAdmissionGuard.RequireWriteAsync(check, nameof(TechnicalPermission), seed.AccessId, default);
                await tx.RollbackAsync();
            });
        }

        var conflict = await Assert.ThrowsAsync<ResourceVersionConflictException>(Edit);
        Assert.Equal("DestinationVerification", conflict.ConflictCause);
        Assert.Equal(original.PublicId, conflict.Blocker?.Id);
        target.HoldRead();
        var running = SapService(db).ObserveAsync(claimed.Id, "worker-prueba");
        try
        {
            await target.WaitUntilEnteredAsync();
            await Assert.ThrowsAsync<ResourceVersionConflictException>(Edit);
        }
        finally { target.Release(); }
        Assert.Equal("Verified", (await running).Status);
        // Simular pérdida de proceso entre el commit de la verificación y el cierre de cola.
        await Edit();
        Assert.Equal("Verified", (await SapService(db).ObserveAsync(claimed.Id, "worker-prueba")).Status);
        await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(claimed.Id, "worker-prueba", new(true));
        await Edit();
        Assert.Equal(1, target.Attempts);
        Assert.Equal("Failed", (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == seed.QueueId)).Status);
        Assert.Equal(original.RowVersion, (await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId)).RowVersion);
        Assert.Single(await db.AuditLogs.Where(x => x.Action == "SapRoleOutcomeResolved").ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ExecutionQueueService(db).RetryByInternalIdAsync(seed.QueueId));
        await db.Set<SapRoleWriteAttempt>().ExecuteUpdateAsync(x => x.SetProperty(a => a.ResolutionJson, "{"));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(Edit);
    }
}
