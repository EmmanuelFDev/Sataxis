using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Theory]
    [InlineData(CertificationCampaignQueueJobTypes.Execute, 0, true, 100)]
    [InlineData(CertificationCampaignQueueJobTypes.Execute, 0, false, 42)]
    [InlineData(CertificationCampaignQueueJobTypes.RetryFailedSources, 0, false, 42)]
    [InlineData("certificationcampaign.execute", 0, true, 100)]
    [InlineData("OtroTrabajo", 5, true, 100)]
    public async Task CertificationProgressStartsInPreparationAndCompletesOnlyOnSuccess(
        string jobType, int initial, bool success, int final)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var job = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.Certification, JobType = jobType,
            Status = ExecutionQueueStatuses.Queued, AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CorrelationId = Guid.NewGuid().ToString("N")
        };
        db.ExecutionQueueItems.Add(job);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var claimed = await service.ClaimNextAsync("progress-worker", TimeSpan.FromMinutes(10));
        Assert.NotNull(claimed);
        Assert.Equal(initial, claimed.ProgressPercent);
        await service.UpdateOwnedProgressByInternalIdAsync(job.Id, "progress-worker", TimeSpan.FromMinutes(10),
            new UpdateExecutionQueueProgressRequest(42, 1, 2, "Comparando accesos"));
        var completed = await service.CompleteOwnedByInternalIdAsync(job.Id, "progress-worker",
            new CompleteExecutionQueueItemRequest(success, ErrorMessage: success ? "" : "Fallo de prueba", Retryable: false));
        Assert.NotNull(completed);
        Assert.Equal(final, completed.ProgressPercent);
        Assert.Equal(success ? ExecutionQueueStatuses.Completed : ExecutionQueueStatuses.Failed, completed.Status);
    }
}
