using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    private static async Task<PolicyAccessReconciliationResult> DispatchPackageContinuationAsync(
        SataxisDbContext db, ApplicationConnectorAccountRecipientAccessService recipients, ExecutionQueueItem continuation)
    {
        var queue = new ExecutionQueueService(db);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db),
            new EffectiveAccessCalculationService(db), null!, recipients);
        // Usar el handler y el despachador reales, con el aplicador de estado disponible.
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        var handler = new AccessImpactQueueJobHandler(impact, null!, null!, lifecycle, null!, null!, null!, executionQueue: queue);
        var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(),
            NullLogger<ExecutionQueueJobDispatcher>.Instance);
        const string worker = "worker-continuacion-prueba";
        continuation.Status = ExecutionQueueStatuses.Running;
        continuation.LockedByWorkerName = worker;
        continuation.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();
        var parent = (await queue.GetByInternalIdAsync(continuation.Id))!;
        var completed = await dispatcher.ProcessAsync(parent, new ContinuationRuntime(), default);
        Assert.True(completed.Success, completed.ResultJson);
        using var parentResult = JsonDocument.Parse(completed.ResultJson);
        Assert.Equal(1, parentResult.RootElement.GetProperty("queued").GetInt32());
        await queue.CompleteOwnedByInternalIdAsync(continuation.Id, worker, completed);
        await db.Entry(continuation).ReloadAsync();
        Assert.NotNull(PolicyAccessReconciliationCheckpoint.Read(continuation.ResultJson));

        var child = Assert.Single(await db.ExecutionQueueItems.Where(item => item.ParentExecutionQueueItemId == continuation.Id).ToArrayAsync());
        Assert.Equal(ExecutionQueueTypes.AccessModelPersonReconciliation, child.JobType);
        Assert.Equal(continuation.EntityId, child.EntityId);
        child.Status = ExecutionQueueStatuses.Running;
        child.LockedByWorkerName = worker;
        child.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();
        var item = (await queue.GetByInternalIdAsync(child.Id))!;
        var result = await dispatcher.ProcessAsync(item, new ContinuationRuntime(), default);
        Assert.True(result.Success, result.ResultJson);
        await queue.CompleteOwnedByInternalIdAsync(child.Id, worker, result);
        using var json = JsonDocument.Parse(result.ResultJson);
        return json.RootElement.GetProperty("reconciliation").Deserialize<PolicyAccessReconciliationResult>()!;
    }

    private sealed class ContinuationRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
    }
}
