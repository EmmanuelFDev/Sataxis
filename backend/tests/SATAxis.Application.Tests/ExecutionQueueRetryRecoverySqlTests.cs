using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueRetryRecoverySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HistoricalAttemptTotalsAreConsistentInListAndDetailWithoutGrantingAnotherAutomaticAttempt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest,
            Status = ExecutionQueueStatuses.Completed, Attempts = 5, MaxAttempts = 3 };
        db.Add(item); await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var detail = await service.GetByInternalIdAsync(item.Id);
        var row = Assert.Single((await service.ListAsync(new SATAxis.Application.Common.PagedRequest(1, 20))).Items);
        Assert.Equal(5, detail!.Attempts); Assert.Equal(5, detail.MaxAttempts);
        Assert.Equal(5, row.Attempts); Assert.Equal(5, row.MaxAttempts);
        await using var check = fixture.CreateContext();
        Assert.Equal(3, (await check.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id)).MaxAttempts);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LostLeasePreservesTheRecordedFailureClassification(bool transient)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (task, item) = await SeedAsync(db);
        task.Status = AccessRemediationStatuses.Failed;
        task.ErrorMessage = "Fallo de prueba ya persistido.";
        task.ResultSummary = JsonSerializer.Serialize(new { externalMutationStarted = false,
            retryEvidence = new AccessRetryEvidence(1, transient, false, false, null) });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Equal(1, await new ExecutionQueueService(db).RecoverStaleRunningItemsAsync());
        await using var check = fixture.CreateContext();
        var saved = await check.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
        Assert.Equal(transient ? ExecutionQueueStatuses.Retry : ExecutionQueueStatuses.Failed, saved.Status);
        Assert.Equal(task.ResultSummary, saved.ResultJson);
        Assert.Equal(task.ErrorMessage, saved.ErrorMessage);
        Assert.Equal(1, saved.Attempts); Assert.Equal(3, saved.MaxAttempts);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LostLeaseUsesFrozenIdempotencyWithoutChangingBudgetOrOverridingControl()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        foreach (var scenario in new[] { "Retry", "Exhausted", "Cancel", "Pause", "NonIdempotent", "Hash", "Later", "LiveOwner", "FreshLease" })
        {
            await using var db = fixture.CreateContext();
            var (task, item) = await SeedAsync(db);
            if (scenario == "Exhausted") item.MaxAttempts = 1;
            if (scenario == "Cancel") item.CancelRequested = true;
            if (scenario == "Pause") item.PauseRequested = true;
            if (scenario == "Hash") task.EffectiveOperationHash = "huella-alterada";
            if (scenario == "NonIdempotent")
            {
                var permission = await db.TechnicalPermissions.SingleAsync(x => x.Id == task.TechnicalPermissionId);
                var command = AccessImpactService.BuildRuntimeCommand(permission,
                    [new TechnicalPermissionOperation { OperationType = "Grant", ExecutionMode = "Automatic", IdempotencyMode = "None" }], "Grant");
                var snapshot = AccessImpactService.BuildEffectiveOperationSnapshot(command, "Grant");
                task.EffectiveOperationSnapshotJson = snapshot.Json; task.EffectiveOperationHash = snapshot.Hash;
            }
            if (scenario == "Later") db.Add(new ExecutionQueueItem { JobType = item.JobType, EntityType = item.EntityType,
                EntityId = task.Id, Status = ExecutionQueueStatuses.Completed, QueueName = item.QueueName });
            if (scenario == "LiveOwner") db.Add(new WorkerNode { WorkerName = item.LockedByWorkerName,
                MachineName = "Prueba", Status = "Running", ActiveThreads = 1, LastHeartbeatAt = DateTimeOffset.UtcNow });
            if (scenario == "FreshLease") item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();

            var recovered = await new ExecutionQueueService(db).RecoverStaleRunningItemsAsync();
            Assert.Equal(scenario is "LiveOwner" or "FreshLease" ? 0 : 1, recovered);
            await using var check = fixture.CreateContext();
            var saved = await check.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
            var savedTask = await check.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
            Assert.Equal(1, saved.Attempts);
            Assert.Equal(scenario == "Exhausted" ? 1 : 3, saved.MaxAttempts);
            if (scenario is "LiveOwner" or "FreshLease")
            {
                Assert.Equal(ExecutionQueueStatuses.Running, saved.Status);
                Assert.Equal(AccessRemediationStatuses.Running, savedTask.Status);
            }
            else if (scenario == "Retry")
            {
                Assert.Equal(ExecutionQueueStatuses.Retry, saved.Status);
                Assert.Equal(AccessRemediationStatuses.PendingExecution, savedTask.Status);
                Assert.Null(saved.FinishedAt);
                Assert.True(saved.AvailableAt > DateTimeOffset.UtcNow);
                Assert.True(AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", saved.ResultJson));
                Assert.True(AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(saved.Attempts, saved.ResultJson));
                Assert.Contains("ReservaPerdida", savedTask.ResultSummary);
            }
            else
            {
                Assert.Equal(ExecutionQueueStatuses.Failed, saved.Status);
                Assert.Equal(scenario == "Later" ? AccessRemediationStatuses.Running : AccessRemediationStatuses.Failed, savedTask.Status);
                if (scenario == "Exhausted")
                    Assert.Null(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(savedTask.Status, savedTask.ResultSummary, false));
            }
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LostLeaseRecoveryRollsBackItsTaskWhenAnotherWorkerRenewsTheQueue()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long itemId; long taskId;
        await using (var seed = fixture.CreateContext())
        {
            var (task, item) = await SeedAsync(seed); itemId = item.Id; taskId = task.Id;
        }
        var interceptor = new NewOwnerOnSave(fixture.Options, itemId);
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(interceptor).Options);
        Assert.Equal(0, await new ExecutionQueueService(db).RecoverStaleRunningItemsAsync());
        await using var check = fixture.CreateContext();
        var saved = await check.ExecutionQueueItems.SingleAsync(x => x.Id == itemId);
        Assert.Equal("worker-nuevo", saved.LockedByWorkerName);
        Assert.Equal(ExecutionQueueStatuses.Running, saved.Status);
        var taskAfter = await check.AccessRemediationTasks.SingleAsync(x => x.Id == taskId);
        Assert.Equal(AccessRemediationStatuses.Running, taskAfter.Status);
        Assert.Empty(taskAfter.ResultSummary);
        Assert.Empty(await check.ExecutionQueueItemLogs.Where(x => x.ExecutionQueueItemId == itemId).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentManualRetriesAuthorizeExactlyOneAdditionalAttemptSql()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long itemId;
        await using (var seed = fixture.CreateContext())
        {
            var item = new ExecutionQueueItem { JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest,
                Status = ExecutionQueueStatuses.Failed, Attempts = 3, MaxAttempts = 3 };
            seed.Add(item); await seed.SaveChangesAsync(); itemId = item.Id;
        }
        var barrier = new RetryBarrier();
        await using var first = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(barrier).Options);
        await using var second = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(barrier).Options);
        var results = await Task.WhenAll(Retry(first), Retry(second));
        Assert.Single(results.Where(x => x));
        await using var check = fixture.CreateContext();
        var saved = await check.ExecutionQueueItems.SingleAsync(x => x.Id == itemId);
        Assert.Equal(ExecutionQueueStatuses.Retry, saved.Status);
        Assert.Equal(3, saved.Attempts);
        Assert.Equal(4, saved.MaxAttempts);

        async Task<bool> Retry(SataxisDbContext context)
        {
            try { await new ExecutionQueueService(context).RetryByInternalIdAsync(itemId); return true; }
            catch (InvalidOperationException) { return false; }
        }
    }

    private static async Task<(AccessRemediationTask Task, ExecutionQueueItem Item)> SeedAsync(SataxisDbContext db)
    {
        var code = "REC-" + Guid.NewGuid().ToString("N")[..8];
        var platform = new TechnicalPlatform { Code = code, Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = code, Name = "Aplicación de prueba" };
        db.AddRange(platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = code, Name = "Conexión de prueba",
            TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = code, Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = code, BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = code, Name = "Permiso de prueba", ConnectorId = connector.Id,
            BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
        db.Add(permission); await db.SaveChangesAsync();
        var command = AccessImpactService.BuildRuntimeCommand(permission,
            [new TechnicalPermissionOperation { OperationType = "Grant", ExecutionMode = "Automatic", IdempotencyMode = "Executor" }], "Grant");
        var snapshot = AccessImpactService.BuildEffectiveOperationSnapshot(command, "Grant");
        var task = new AccessRemediationTask { TaskNumber = code, ConnectorId = connector.Id, TechnicalPermissionId = permission.Id,
            TechnicalPlatformId = platform.Id, BusinessApplicationId = application.Id, Status = AccessRemediationStatuses.Running,
            RemediationType = "GovernedPermissionGrant", RecommendedAction = "Asignar el Permiso Técnico a la Cuenta",
            IsDryRunOnly = false, IsAutomatic = true, EffectiveOperationSnapshotJson = snapshot.Json, EffectiveOperationHash = snapshot.Hash };
        db.Add(task); await db.SaveChangesAsync();
        var old = DateTimeOffset.UtcNow.AddMinutes(-20);
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, QueueName = ExecutionQueueNames.IamAccess,
            Status = ExecutionQueueStatuses.Running, Attempts = 1, MaxAttempts = 3, StartedAt = old,
            LastHeartbeatAt = old, LockedUntil = old.AddMinutes(10), LockedByWorkerName = code,
            PayloadJson = $"{{\"accessRemediationTaskId\":{task.Id},\"isDryRun\":false}}" };
        db.Add(item); await db.SaveChangesAsync();
        return (task, item);
    }

    private sealed class NewOwnerOnSave(DbContextOptions<SataxisDbContext> options, long itemId) : SaveChangesInterceptor
    {
        private bool _used;
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (_used || eventData.Context is not SataxisDbContext context
                || !context.ChangeTracker.Entries<ExecutionQueueItem>().Any(x => x.State == EntityState.Modified)) return result;
            _used = true;
            await using var worker = new SataxisDbContext(options);
            var item = await worker.ExecutionQueueItems.SingleAsync(x => x.Id == itemId, cancellationToken);
            item.LockedByWorkerName = "worker-nuevo"; item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            item.LastHeartbeatAt = DateTimeOffset.UtcNow;
            await worker.SaveChangesAsync(cancellationToken);
            return result;
        }
    }

    private sealed class RetryBarrier : SaveChangesInterceptor
    {
        private int _entries;
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context is not SataxisDbContext context || !context.ChangeTracker.Entries<ExecutionQueueItem>()
                .Any(x => x.State == EntityState.Modified && x.Entity.Status == ExecutionQueueStatuses.Retry)) return result;
            if (Interlocked.Increment(ref _entries) <= 2)
            {
                if (Volatile.Read(ref _entries) == 2) _ready.TrySetResult();
                await _ready.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }
}
