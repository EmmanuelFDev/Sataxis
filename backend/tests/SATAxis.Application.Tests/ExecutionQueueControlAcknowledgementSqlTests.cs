using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueControlAcknowledgementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(ExecutionQueueTypes.ConnectorRead, false)]
    [InlineData(ExecutionQueueTypes.ConnectorRead, true)]
    [InlineData(ExecutionQueueTypes.ReportGeneration, false)]
    [InlineData(ExecutionQueueTypes.ReportGeneration, true)]
    public async Task OwningWorkerAcknowledgesControlWithoutLosingItsLeaseOrRetrying(string jobType, bool cancel)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var job = new ExecutionQueueItem
        {
            JobType = jobType, Status = ExecutionQueueStatuses.Running, Attempts = 3, MaxAttempts = 3,
            StartedAt = DateTimeOffset.UtcNow, LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5),
            LockedByWorkerName = "control-propio", PauseRequested = !cancel, CancelRequested = cancel
        };
        db.Add(job); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var acknowledgement = new CompleteExecutionQueueItemRequest(false, ErrorMessage: "Control solicitado por la Persona.",
            ErrorCode: "EXECUTION_CONTROL_REQUESTED") { ExpectedAttempt = 3 };
        await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() => queue.CompleteOwnedByInternalIdAsync(
            job.Id, "control-propio", acknowledgement with { ExpectedAttempt = 2 }));
        Assert.Equal(ExecutionQueueStatuses.Running, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).Status);
        var result = await queue.CompleteOwnedByInternalIdAsync(job.Id, "control-propio", acknowledgement);
        Assert.Equal(cancel ? ExecutionQueueStatuses.Cancelled : ExecutionQueueStatuses.Paused, result!.Status);
        db.ChangeTracker.Clear();
        var retained = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(3, retained.Attempts); Assert.Equal(3, retained.MaxAttempts);
        Assert.Null(retained.LockedUntil); Assert.Equal("", retained.LockedByWorkerName);
        Assert.Equal(cancel, retained.FinishedAt.HasValue);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
