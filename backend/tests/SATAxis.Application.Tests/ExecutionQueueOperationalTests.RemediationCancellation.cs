using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Theory]
    [InlineData("{\"externalMutationStarted\":false}", true)]
    [InlineData("{\"externalMutationStarted\":true}", false)]
    [InlineData("{}", false)]
    public async Task RunningCancellationWaitsForWorkerAndPreservesUncertainEffect(string evidence, bool safe)
    {
        await using var db = CreateDatabase();
        var task = new AccessRemediationTask { TaskNumber = "CANCEL-RUN", Status = AccessRemediationStatuses.Running,
            ResultSummary = evidence, IsDryRunOnly = false };
        db.Add(task);
        await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Running,
            Attempts = 1, LockedByWorkerName = "worker-cancel", ResultJson = evidence };
        db.Add(item);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        await service.CancelAsync(item.PublicId, "Solicitar cancelación sin asumir el efecto");
        Assert.Equal(AccessRemediationStatuses.Running, task.Status);
        Assert.Equal(ExecutionQueueStatuses.Running, item.Status);
        await service.CompleteOwnedByInternalIdAsync(item.Id, "worker-cancel",
            new CompleteExecutionQueueItemRequest(Success: false, ResultJson: evidence, Retryable: false));
        db.ChangeTracker.Clear();
        var persisted = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        Assert.Equal(safe ? AccessRemediationStatuses.Cancelled : AccessRemediationStatuses.Failed, persisted.Status);
        Assert.Equal(safe ? ExecutionQueueStatuses.Cancelled : ExecutionQueueStatuses.Failed,
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id)).Status);
        Assert.Equal(evidence, persisted.ResultSummary);
    }
}
