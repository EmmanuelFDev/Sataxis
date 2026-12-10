using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessRemediationConcurrencyTests
{
    private static readonly InMemoryDatabaseRoot DatabaseRoot = new();

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TransientFailureIsNotRetriedAfterPossibleExternalMutation(bool mutationStarted, bool retryable)
    {
        var failure = AccessImpactService.CreateAccessRemediationExecutionException(
            new TimeoutException("Tiempo de espera agotado."), mutationStarted);
        Assert.Equal(retryable, failure.Retryable);
        Assert.Equal(!mutationStarted, AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(failure.ResultJson));
        using var result = JsonDocument.Parse(failure.ResultJson);
        Assert.Equal(failure.ErrorCode, result.RootElement.GetProperty("failureCode").GetString());
        Assert.Equal(failure.Message, result.RootElement.GetProperty("message").GetString());
        Assert.Equal(retryable, result.RootElement.GetProperty("retryable").GetBoolean());
        if (mutationStarted) Assert.Equal("ACCESS_REMEDIATION_FAILED_AFTER_PLATFORM", failure.ErrorCode);
    }

    [Fact]
    public void KnownRecipientFailureKeepsItsCauseWithoutInventingAnExternalFailure()
    {
        var original = new SataxisExecutionException(AccessRemediationFailureCodes.AccountRecipientRequired,
            "Falta vincular una Cuenta receptora.", false,
            "Resuelva el vínculo y solicite una nueva sincronización.",
            resultJson: "{\"message\":\"Destino sin receptora.\"}");
        var failure = AccessImpactService.CreateAccessRemediationExecutionException(original, false);
        Assert.Equal(original.ErrorCode, failure.ErrorCode);
        Assert.Equal(original.UserAction, failure.UserAction);
        Assert.False(failure.Retryable);
        Assert.Equal(original.ErrorCode, AccessRemediationFailureCodes.GetManualRetryFailureCode(failure.ResultJson));
        Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically(AccessRemediationStatuses.Failed, failure.ResultJson));
        Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(failure.ResultJson));
        using var result = JsonDocument.Parse(failure.ResultJson);
        Assert.Equal(original.Message, result.RootElement.GetProperty("message").GetString());
        Assert.Equal(original.ResultJson, result.RootElement.GetProperty("resultJson").GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"externalMutationStarted\":true}")]
    public async Task FailedTaskCannotBypassTheQueueSafetyGuardThroughDirectExecution(string previousResult)
    {
        await using var db = CreateDatabase(NewDatabaseName(), DatabaseRoot);
        var task = new AccessRemediationTask
        {
            TaskNumber = "PRUEBA-REINTENTO-SEGURO", Status = AccessRemediationStatuses.Failed,
            ResultSummary = previousResult, ErrorMessage = "Error previo"
        };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        var exception = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            CreateService(db).ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
                new AutomatedRemediationRequest(IsDryRun: false)));
        Assert.Equal("ACCESS_REMEDIATION_REQUIRES_VERIFICATION", exception.ErrorCode);
        Assert.False(exception.Retryable);
        Assert.Equal(AccessRemediationStatuses.Failed, task.Status);
        Assert.Equal(previousResult, task.ResultSummary);
        Assert.Empty(await db.AutomatedRemediationRuns.ToListAsync());
    }

    [Fact]
    public async Task TransitionToRunningCompletesWithoutConcurrency()
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root);

        await using var db = CreateDatabase(databaseName, root);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        var service = CreateService(db);

        var result = await service.TransitionAccessRemediationTaskToRunningAsync(
            task,
            new AutomatedRemediationRequest(IsDryRun: true));

        Assert.Equal(AccessRemediationStatuses.Running, result.Status);
    }

    [Theory]
    [InlineData(AccessRemediationStatuses.PendingExecution)]
    [InlineData(AccessRemediationStatuses.Failed)]
    public async Task TransitionToRunningReloadsAndRetriesOneSafePrePlatformConflict(string initialStatus)
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root, initialStatus);
        await using var writer = CreateDatabase(databaseName, root);
        var interceptor = new ControlledConcurrencyInterceptor(async cancellationToken =>
        {
            var concurrent = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == taskId, cancellationToken);
            concurrent.ResultSummary = "Actualización concurrente sin cambio de operación.";
            await writer.SaveChangesAsync(cancellationToken);
        });
        await using var db = CreateDatabase(databaseName, root, interceptor);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        var service = CreateService(db);

        var result = await service.TransitionAccessRemediationTaskToRunningAsync(
            task,
            new AutomatedRemediationRequest(IsDryRun: true));

        Assert.Equal(AccessRemediationStatuses.Running, result.Status);
        Assert.Equal(1, interceptor.ThrownCount);
        await using var verification = CreateDatabase(databaseName, root);
        Assert.Equal(
            AccessRemediationStatuses.Running,
            (await verification.AccessRemediationTasks.SingleAsync(x => x.Id == taskId)).Status);
    }

    [Fact]
    public async Task TransitionStopsWithPrePlatformPolicyAfterSecondConflict()
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root);
        var concurrentWrite = 0;
        await using var writer = CreateDatabase(databaseName, root);
        var interceptor = new ControlledConcurrencyInterceptor(async cancellationToken =>
        {
            var concurrent = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == taskId, cancellationToken);
            concurrent.ResultSummary = $"Actualización concurrente {++concurrentWrite}.";
            await writer.SaveChangesAsync(cancellationToken);
        }, throwCount: 2);
        await using var db = CreateDatabase(databaseName, root, interceptor);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        var service = CreateService(db);

        var exception = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            service.TransitionAccessRemediationTaskToRunningAsync(
                task,
                new AutomatedRemediationRequest(IsDryRun: true)));

        Assert.Equal("ACCESS_REMEDIATION_CONCURRENCY_BEFORE_PLATFORM", exception.ErrorCode);
        Assert.True(exception.Retryable);
        Assert.Equal(2, interceptor.ThrownCount);
        await using var verification = CreateDatabase(databaseName, root);
        Assert.Equal(
            AccessRemediationStatuses.PendingExecution,
            (await verification.AccessRemediationTasks.SingleAsync(x => x.Id == taskId)).Status);
    }

    [Fact]
    public async Task TransitionDoesNotOverwriteConcurrentTerminalState()
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root);
        await using var writer = CreateDatabase(databaseName, root);
        var interceptor = new ControlledConcurrencyInterceptor(async cancellationToken =>
        {
            var concurrent = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == taskId, cancellationToken);
            concurrent.Status = AccessRemediationStatuses.Cancelled;
            await writer.SaveChangesAsync(cancellationToken);
        });
        await using var db = CreateDatabase(databaseName, root, interceptor);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        var service = CreateService(db);

        var exception = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            service.TransitionAccessRemediationTaskToRunningAsync(
                task,
                new AutomatedRemediationRequest(IsDryRun: true)));

        Assert.Equal("ACCESS_REMEDIATION_CONCURRENT_TERMINAL_STATE", exception.ErrorCode);
        Assert.False(exception.Retryable);
        await using var verification = CreateDatabase(databaseName, root);
        Assert.Equal(
            AccessRemediationStatuses.Cancelled,
            (await verification.AccessRemediationTasks.SingleAsync(x => x.Id == taskId)).Status);
    }

    [Fact]
    public async Task TransitionRejectsConcurrentOperationChange()
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root);
        await using var writer = CreateDatabase(databaseName, root);
        var interceptor = new ControlledConcurrencyInterceptor(async cancellationToken =>
        {
            var concurrent = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == taskId, cancellationToken);
            concurrent.RecommendedAction = "Revoke";
            await writer.SaveChangesAsync(cancellationToken);
        });
        await using var db = CreateDatabase(databaseName, root, interceptor);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        var service = CreateService(db);

        var exception = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            service.TransitionAccessRemediationTaskToRunningAsync(
                task,
                new AutomatedRemediationRequest(IsDryRun: true)));

        Assert.Equal("ACCESS_REMEDIATION_CONCURRENT_OPERATION_CHANGED", exception.ErrorCode);
        Assert.False(exception.Retryable);
    }

    [Fact]
    public async Task TransitionRejectsDifferentRunningOwnerWithoutStartingPlatformWork()
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root);
        long currentQueueItemId;
        await using (var seed = CreateDatabase(databaseName, root))
        {
            var current = QueueItem(taskId, "worker-actual");
            seed.ExecutionQueueItems.Add(current);
            await seed.SaveChangesAsync();
            currentQueueItemId = current.Id;
        }

        Guid otherQueueItemPublicId = Guid.Empty;
        await using var writer = CreateDatabase(databaseName, root);
        var interceptor = new ControlledConcurrencyInterceptor(async cancellationToken =>
        {
            var concurrent = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == taskId, cancellationToken);
            concurrent.Status = AccessRemediationStatuses.Running;
            var other = QueueItem(taskId, "worker-otro");
            writer.ExecutionQueueItems.Add(other);
            await writer.SaveChangesAsync(cancellationToken);
            otherQueueItemPublicId = other.PublicId;
        });
        await using var db = CreateDatabase(databaseName, root, interceptor);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        var service = CreateService(db);

        var exception = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            service.TransitionAccessRemediationTaskToRunningAsync(
                task,
                new AutomatedRemediationRequest(
                    IsDryRun: false,
                    InternalExecutionQueueItemId: currentQueueItemId,
                    ExecutionQueueWorkerName: "worker-actual")));

        Assert.Equal("ACCESS_REMEDIATION_ALREADY_RUNNING", exception.ErrorCode);
        Assert.False(exception.Retryable);
        Assert.Contains(otherQueueItemPublicId.ToString("D"), exception.ResultJson, StringComparison.Ordinal);
        Assert.Contains("worker-otro", exception.ResultJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransitionPreservesQueueLeaseOwnershipChecks()
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root);
        long queueItemId;
        await using (var seed = CreateDatabase(databaseName, root))
        {
            var queueItem = QueueItem(taskId, "worker-dueno");
            seed.ExecutionQueueItems.Add(queueItem);
            await seed.SaveChangesAsync();
            queueItemId = queueItem.Id;
        }
        await using var db = CreateDatabase(databaseName, root);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        var service = CreateService(db);

        await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() =>
            service.TransitionAccessRemediationTaskToRunningAsync(
                task,
                new AutomatedRemediationRequest(
                    IsDryRun: true,
                    InternalExecutionQueueItemId: queueItemId,
                    ExecutionQueueWorkerName: "worker-ajeno")));

        await using var verification = CreateDatabase(databaseName, root);
        Assert.Equal(
            AccessRemediationStatuses.PendingExecution,
            (await verification.AccessRemediationTasks.SingleAsync(x => x.Id == taskId)).Status);
    }

    [Fact]
    public async Task EarlyFailurePersistenceReloadsAndRetriesBeforePlatform()
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root);
        await using var writer = CreateDatabase(databaseName, root);
        var interceptor = new ControlledConcurrencyInterceptor(async cancellationToken =>
        {
            var concurrent = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == taskId, cancellationToken);
            concurrent.ResultSummary = "Actualización concurrente antes del error temprano.";
            await writer.SaveChangesAsync(cancellationToken);
        });
        await using var db = CreateDatabase(databaseName, root, interceptor);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        var service = CreateService(db);

        var persisted = await service.PersistAccessRemediationPrePlatformOutcomeAsync(
            task,
            new AutomatedRemediationRequest(IsDryRun: true),
            "La Cuenta asociada ya no está disponible.",
            AccessRemediationStatuses.Failed,
            allowCurrentRunning: false,
            CancellationToken.None);

        Assert.Equal(AccessRemediationStatuses.Failed, persisted.Task.Status);
        Assert.Equal(AccessRemediationStatuses.Failed, persisted.Result.Status);
        await using var verification = CreateDatabase(databaseName, root);
        Assert.Equal(1, await verification.AutomatedRemediationRuns.CountAsync());
    }

    [Theory]
    [InlineData(AccessRemediationStatuses.PendingExecution, AccessRemediationStatuses.Failed)]
    [InlineData(AccessRemediationStatuses.Running, AccessRemediationStatuses.Failed)]
    [InlineData(AccessRemediationStatuses.Cancelled, AccessRemediationStatuses.Cancelled)]
    public async Task FailurePersistenceUpdatesOnlyStillExecutableStates(
        string initialStatus,
        string expectedStatus
    )
    {
        var databaseName = NewDatabaseName();
        var root = DatabaseRoot;
        var taskId = await SeedTaskAsync(databaseName, root, initialStatus);
        await using var db = CreateDatabase(databaseName, root);
        var service = CreateService(db);

        await service.PersistAccessRemediationFailureAsync(
            taskId,
            "Falla controlada de persistencia.",
            CancellationToken.None);

        await using var verification = CreateDatabase(databaseName, root);
        var task = await verification.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        Assert.Equal(expectedStatus, task.Status);
        if (expectedStatus == AccessRemediationStatuses.Failed)
        {
            Assert.Equal("Falla controlada de persistencia.", task.ErrorMessage);
        }
    }

    [Fact]
    public void PhasePolicyAllowsOnlyPrePlatformRetry()
    {
        var concurrency = new DbUpdateConcurrencyException("Conflicto simulado.");

        var before = AccessImpactService.CreateAccessRemediationConcurrencyException(
            Guid.NewGuid(), AccessRemediationStatuses.PendingExecution, platformEffectPossible: false, concurrency);
        var after = AccessImpactService.CreateAccessRemediationConcurrencyException(
            Guid.NewGuid(), AccessRemediationStatuses.Running, platformEffectPossible: true, concurrency);

        Assert.Equal("ACCESS_REMEDIATION_CONCURRENCY_BEFORE_PLATFORM", before.ErrorCode);
        Assert.True(before.Retryable);
        Assert.Contains("AntesDePlataforma", before.ResultJson, StringComparison.Ordinal);
        Assert.Equal("ACCESS_REMEDIATION_CONCURRENCY_AFTER_PLATFORM", after.ErrorCode);
        Assert.False(after.Retryable);
        Assert.Contains("DespuesDeIniciarPlataforma", after.ResultJson, StringComparison.Ordinal);
    }

    private static AccessImpactService CreateService(SataxisDbContext db)
    {
        return new AccessImpactService(db, null!, null!, null!);
    }

    private static async Task<long> SeedTaskAsync(
        string databaseName,
        InMemoryDatabaseRoot root,
        string status = AccessRemediationStatuses.PendingExecution
    )
    {
        await using var db = CreateDatabase(databaseName, root);
        var task = new AccessRemediationTask
        {
            TaskNumber = "TASK-" + Guid.NewGuid().ToString("N"),
            RemediationType = "AutomaticPermissionGrant",
            RecommendedAction = "Grant",
            EffectiveOperationHash = "operation-hash",
            AssignmentSourcesSnapshotJson = "[]",
            Status = status,
            IsAutomatic = true,
            IsDryRunOnly = false
        };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        return task.Id;
    }

    private static ExecutionQueueItem QueueItem(long taskId, string workerName)
    {
        return new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.PlatformRemediation,
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Running,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10),
            LockedByWorkerName = workerName,
            LastHeartbeatAt = DateTimeOffset.UtcNow,
            CorrelationId = Guid.NewGuid().ToString("N"),
            EntityType = nameof(AccessRemediationTask),
            EntityId = taskId,
            PayloadJson = $"{{\"accessRemediationTaskId\":{taskId}}}",
            Attempts = 1,
            MaxAttempts = 3
        };
    }

    private static SataxisDbContext CreateDatabase(
        string databaseName,
        InMemoryDatabaseRoot root,
        SaveChangesInterceptor? interceptor = null
    )
    {
        var builder = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(databaseName, root)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        if (interceptor is not null)
        {
            builder.AddInterceptors(interceptor);
        }
        var db = new SataxisDbContext(builder.Options);
        db.Database.EnsureCreated();
        return db;
    }

    private static string NewDatabaseName()
    {
        return "access-remediation-concurrency-" + Guid.NewGuid().ToString("N");
    }

    private sealed class ControlledConcurrencyInterceptor(
        Func<CancellationToken, Task> beforeThrow,
        int throwCount = 1
    ) : SaveChangesInterceptor
    {
        private int _remaining = throwCount;

        public int ThrownCount { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Interlocked.Decrement(ref _remaining) >= 0)
            {
                await beforeThrow(cancellationToken);
                ThrownCount++;
                throw new DbUpdateConcurrencyException("Conflicto de concurrencia optimista simulado.");
            }
            return result;
        }
    }
}
