using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Theory]
    [InlineData(1, 3, 4)]
    [InlineData(3, 3, 4)]
    [InlineData(5, 3, 6)]
    public async Task ManualRetryAddsOneAuthorizedAttemptAndClaimCountsOnlyRealExecution(int attempts, int maximum, int authorized)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = new ExecutionQueueItem { JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest,
            Status = ExecutionQueueStatuses.Failed, Attempts = attempts, MaxAttempts = maximum };
        db.Add(item); await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);

        var queued = await service.RetryByInternalIdAsync(item.Id);
        Assert.Equal(attempts, queued!.Attempts);
        Assert.Equal(authorized, queued.MaxAttempts);
        Assert.Equal(authorized, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id)).MaxAttempts);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RetryByInternalIdAsync(item.Id));

        var claimed = await service.ClaimNextAsync("worker-intentos", TimeSpan.FromMinutes(1));
        Assert.NotNull(claimed);
        Assert.Equal(attempts + 1, claimed.Attempts);
        Assert.Equal(authorized, claimed.MaxAttempts);
    }

    [Fact]
    public async Task RepeatedManualRetriesPreserveHistoryAndNeverRenewTheWholeAutomaticBudget()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = new ExecutionQueueItem { JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest,
            Status = ExecutionQueueStatuses.Failed, Attempts = 3, MaxAttempts = 3 };
        db.Add(item); await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        for (var expected = 4; expected <= 6; expected++)
        {
            var queued = await service.RetryByInternalIdAsync(item.Id);
            Assert.Equal(expected - 1, queued!.Attempts);
            Assert.Equal(expected, queued.MaxAttempts);
            var claimed = await service.ClaimNextAsync("worker-intentos", TimeSpan.FromMinutes(1));
            Assert.Equal(expected, claimed!.Attempts);
            Assert.Equal(expected, claimed.MaxAttempts);
            var failed = await service.CompleteByInternalIdAsync(item.Id,
                new(false, "{}", "Fallo transitorio de prueba", Retryable: true));
            Assert.Equal(ExecutionQueueStatuses.Failed, failed!.Status);
        }
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(3, 4)]
    public async Task ResumeAuthorizesAnotherAttemptOnlyWhenAnExecutionWasActuallyPaused(int attempts, int maximum)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = new ExecutionQueueItem { JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest,
            Status = ExecutionQueueStatuses.Paused, Attempts = attempts, MaxAttempts = 3, PauseRequested = true };
        db.Add(item); await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var resumed = await service.ResumeByInternalIdAsync(item.Id, "Prueba");
        Assert.Equal(attempts, resumed!.Attempts);
        Assert.Equal(maximum, resumed.MaxAttempts);
        var claimed = await service.ClaimNextAsync("worker-intentos", TimeSpan.FromMinutes(1));
        Assert.Equal(attempts + 1, claimed!.Attempts);
        Assert.Equal(maximum, claimed.MaxAttempts);
    }

    [Fact]
    public async Task WithdrawnPauseKeepsAnAuthorizedSlotForItsCheckpointContinuation()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = new ExecutionQueueItem { JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest,
            Status = ExecutionQueueStatuses.Running, Attempts = 3, MaxAttempts = 3 };
        db.Add(item); await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var queued = await service.CompleteByInternalIdAsync(item.Id,
            new(false, "{}", ErrorCode: "EXECUTION_CONTROL_REQUESTED"));
        Assert.Equal(ExecutionQueueStatuses.Queued, queued!.Status);
        Assert.Equal(3, queued.Attempts);
        Assert.Equal(4, queued.MaxAttempts);
        var claimed = await service.ClaimNextAsync("worker-intentos", TimeSpan.FromMinutes(1));
        Assert.Equal(4, claimed!.Attempts);
        Assert.Equal(4, claimed.MaxAttempts);
    }

    [Fact]
    public async Task AutomaticRetryConsumesTheOriginalBudgetWithoutExpandingIt()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = new ExecutionQueueItem { JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest,
            Status = ExecutionQueueStatuses.Running, Attempts = 2, MaxAttempts = 3 };
        db.Add(item); await db.SaveChangesAsync();
        var retried = await new ExecutionQueueService(db).CompleteByInternalIdAsync(item.Id,
            new(false, "{}", "Fallo transitorio de prueba", Retryable: true));
        Assert.Equal(ExecutionQueueStatuses.Retry, retried!.Status);
        Assert.Equal(2, retried.Attempts);
        Assert.Equal(3, retried.MaxAttempts);
    }
}
