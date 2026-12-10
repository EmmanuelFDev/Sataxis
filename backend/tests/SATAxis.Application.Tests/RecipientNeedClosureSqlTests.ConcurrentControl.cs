using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Fact]
    public async Task ConcurrentClaimAndCancelPreserveTheClaimedLeaseOrTheUnstartedCancellation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var seed = await SeedAsync(setup, false);
        var job = await RegisterClosureBlockerAsync(setup, seed, remediation: false, queued: true);
        await using var claimant = fixture.CreateContext();
        await using var controller = fixture.CreateContext();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Claim()
        {
            await start.Task;
            await new ExecutionQueueService(claimant).ClaimNextAsync("worker-concurrente", TimeSpan.FromMinutes(5), deadline.Token);
        }
        async Task Cancel()
        {
            await start.Task;
            await ClosureQueue(controller).CancelByInternalIdAsync(job.Id, "Cancelación concurrente", deadline.Token);
        }
        var claim = Claim();
        var cancel = Cancel();
        start.SetResult();
        await Task.WhenAll(claim, cancel);
        await using var check = fixture.CreateContext();
        var saved = await check.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == job.Id);
        Assert.True(saved.CancelRequested);
        Assert.Equal("Cancelación concurrente", saved.CancelReason);
        if (saved.Status == ExecutionQueueStatuses.Running)
        {
            Assert.Equal(1, saved.Attempts);
            Assert.Equal("worker-concurrente", saved.LockedByWorkerName);
            Assert.NotNull(saved.LockedUntil);
        }
        else
        {
            Assert.Equal(ExecutionQueueStatuses.Cancelled, saved.Status);
            Assert.Equal(0, saved.Attempts);
            Assert.Null(saved.LockedUntil);
        }
    }
}
