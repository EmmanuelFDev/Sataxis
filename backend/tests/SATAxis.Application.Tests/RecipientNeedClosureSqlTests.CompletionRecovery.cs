using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Fact]
    public async Task CompletionTimeoutKeepsVerifiedResultAndHeartbeatThenResumesOnlyClosure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, false);
        var job = await CompletionJobAsync(db, seed.TaskId);
        await using var blocker = new SqlConnection(db.Database.GetConnectionString()); await blocker.OpenAsync();
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
        await using (var command = blocker.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'SATAxis.ExecutionQueue.ModelRegistration', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=0; IF @r<0 THROW 50000, 'No se obtuvo la reserva de prueba.', 1;";
            await command.ExecuteNonQueryAsync();
        }
        var completion = ClosureQueue(db).CompleteOwnedByInternalIdAsync(job.Id, "worker-cierre",
            new(true, "{\"Status\":\"Verified\"}") { ExpectedAttempt = 1 });
        await using (var observer = fixture.CreateContext())
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (!await observer.ExecutionQueueItems.AsNoTracking().AnyAsync(x => x.Id == job.Id
                       && x.ResultJson.Contains(ExecutionQueueCompletionCheckpoint.ResultProperty), timeout.Token))
                await Task.Delay(30, timeout.Token);
            var heartbeat = new ExecutionQueueService(observer).HeartbeatByInternalIdAsync(job.Id, "worker-cierre", TimeSpan.FromMinutes(10), timeout.Token);
            await heartbeat;
            await new ExecutionQueueService(observer).UpdateOwnedProgressByInternalIdAsync(job.Id, "worker-cierre", TimeSpan.FromMinutes(10),
                new(ProgressPercent: 96, ProgressMessage: "Comprobación de progreso durante la espera"), timeout.Token);
            Assert.False(completion.IsCompleted);
        }
        var deferred = Assert.IsType<ExecutionQueueItemDto>(await completion.WaitAsync(TimeSpan.FromSeconds(25)));
        Assert.Equal(ExecutionQueueStatuses.Retry, deferred.Status);
        Assert.Equal(AccessRemediationStatuses.Verified, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status);
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        await transaction.RollbackAsync();
        job = await db.ExecutionQueueItems.SingleAsync(x => x.Id == job.Id);
        job.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1); // Adelantar el reloj del escenario evita esperar el backoff operativo.
        await db.SaveChangesAsync();
        await CompleteWithoutExecutorAsync(db, job.Id);
        Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalVerifiedReservationFailureCanRetryOnlyItsCompletion(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, role);
        var job = await CompletionJobAsync(db, seed.TaskId);
        job.Status = ExecutionQueueStatuses.Failed; job.LockedByWorkerName = ""; job.LockedUntil = null;
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        job.FinishedAt = DateTimeOffset.UtcNow.AddSeconds(1);
        job.ResultJson = "{\"errorCode\":\"REGISTRATION_RESERVATION_TIMEOUT\",\"retryable\":false}";
        await db.SaveChangesAsync();
        var queue = ClosureQueue(db);
        Assert.NotNull((await queue.GetByInternalIdAsync(job.Id))!.RetryBlockReason);
        var run = new AutomatedRemediationRun { AccessRemediationTaskId = task.Id,
            Status = AccessRemediationStatuses.Verified, ResultJson = "{\"operations\":[]}" };
        db.Add(run); await db.SaveChangesAsync();
        Assert.NotNull((await queue.GetByInternalIdAsync(job.Id))!.RetryBlockReason);
        run.IsDryRun = false; await db.SaveChangesAsync();
        Assert.NotNull((await queue.GetByInternalIdAsync(job.Id))!.RetryBlockReason);
        run.ExecutedAt = DateTimeOffset.UtcNow; job.FinishedAt = DateTimeOffset.UtcNow.AddSeconds(1);
        await db.SaveChangesAsync();
        var newer = await CompletionJobAsync(db, seed.TaskId);
        Assert.NotNull((await queue.GetByInternalIdAsync(job.Id))!.RetryBlockReason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(job.Id));
        db.ChangeTracker.Clear();
        newer = await db.ExecutionQueueItems.SingleAsync(x => x.Id == newer.Id);
        newer.IsDeleted = true; await db.SaveChangesAsync();
        task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        job = await db.ExecutionQueueItems.SingleAsync(x => x.Id == job.Id);
        var view = Assert.IsType<ExecutionQueueItemDto>(await queue.GetByInternalIdAsync(job.Id));
        Assert.Null(view.RetryBlockReason);
        Assert.True(ExecutionQueueActionPolicy.Evaluate(view, true).CanRetry.Allowed);
        Assert.False(ExecutionQueueActionPolicy.Evaluate(view, false).CanRetry.Allowed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CancelByInternalIdAsync(job.Id, "No debe cancelar el resultado confirmado"));
        var retried = Assert.IsType<ExecutionQueueItemDto>(await queue.RetryByInternalIdAsync(job.Id));
        Assert.Equal(ExecutionQueueStatuses.Retry, retried.Status);
        Assert.Equal(AccessRemediationStatuses.Verified, task.Status);
        Assert.Equal("{}", job.PayloadJson);
        await CompleteWithoutExecutorAsync(db, job.Id);
        Assert.Single(await db.AutomatedRemediationRuns.ToArrayAsync());
        Assert.Single(await db.PlatformAccessChangeEvidence.ToArrayAsync());
        Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
    }

    [Theory]
    [InlineData(ExecutionQueueTypes.AccessRemediationExecution, false)]
    [InlineData(ExecutionQueueSystemJobTypes.QueueSmokeTest, true)]
    public async Task CompletionCallbackRollbackPreservesCheckpointForManualRecovery(string jobType, bool throughClaim)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var job = await CompletionJobAsync(db, seed.TaskId); job.JobType = jobType;
        job.PayloadJson = "{\"alcance\":\"cierre\"}";
        await db.SaveChangesAsync();
        var ownerQueue = ClosureQueue(db);
        await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() => ownerQueue.CompleteOwnedByInternalIdAsync(job.Id, "otro-worker", new(true)));
        await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() => ownerQueue.CompleteOwnedByInternalIdAsync(job.Id, "worker-cierre", new(true) { ExpectedAttempt = 2 }));
        job = await db.ExecutionQueueItems.SingleAsync(x => x.Id == job.Id);
        Assert.False(ExecutionQueueCompletionCheckpoint.Contains(job.ResultJson));
        var continuation = System.Reflection.DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, FailingCompletionContinuation>();
        var probe = (FailingCompletionContinuation)continuation;
        probe.Continue = async () =>
        {
            await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
            throw new InvalidOperationException("Fallo controlado después del cierre lógico.");
        };
        var queue = new ExecutionQueueService(db, recipientAccess: () => continuation);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CompleteOwnedByInternalIdAsync(job.Id, "worker-cierre", new(true)));
        db.ChangeTracker.Clear();
        job = await db.ExecutionQueueItems.SingleAsync(x => x.Id == job.Id);
        Assert.NotNull(ExecutionQueueCompletionCheckpoint.Read(job.ResultJson, job.PublicId, job.JobType, job.EntityType, job.EntityId, job.PayloadJson));
        Assert.Equal(ExecutionQueueStatuses.Running, job.Status);
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        // Expirar la reserva para ejercitar la recuperación real, incluso con órdenes tardías.
        job.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-20);
        job.LastHeartbeatAt = job.LastProgressAt = job.StartedAt = job.LockedUntil;
        job.MaxAttempts = job.Attempts; job.CancelRequested = true; job.PauseRequested = true;
        await db.SaveChangesAsync();
        if (throughClaim) Assert.Null(await ClosureQueue(db).ClaimNextAsync("worker-recuperador", TimeSpan.FromMinutes(10)));
        else Assert.Equal(1, await ClosureQueue(db).RecoverStaleRunningItemsAsync());
        await db.Entry(job).ReloadAsync();
        Assert.Equal(ExecutionQueueStatuses.Failed, job.Status);
        Assert.False(job.CancelRequested); Assert.False(job.PauseRequested);
        Assert.Equal(AccessRemediationStatuses.Verified, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status);
        var listed = Assert.Single((await ClosureQueue(db).ListAsync(new PagedRequest())).Items);
        Assert.Null(listed.RetryBlockReason);
        Assert.False(ExecutionQueueActionPolicy.Evaluate(listed, true).CanCancel.Allowed);
        Assert.False(ExecutionQueueActionPolicy.Evaluate(listed, true).CanPause.Allowed);
        Assert.Equal("{}", listed.PublicPayloadJson);
        Assert.DoesNotContain(ExecutionQueueCompletionCheckpoint.ResultProperty, listed.PublicResultJson);
        await ClosureQueue(db).RetryByInternalIdAsync(job.Id);
        await CompleteWithoutExecutorAsync(db, job.Id);
    }

    [Fact]
    public async Task CompletionCheckpointRejectsAnotherPayloadAndDoesNotAuthorizeExternalReplay()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var job = await CompletionJobAsync(db, seed.TaskId);
        job.ResultJson = ExecutionQueueCompletionCheckpoint.Create(job.PublicId, job.JobType, job.EntityType, job.EntityId,
            job.PayloadJson, new(true)).Write("{}");
        Assert.DoesNotContain(ExecutionQueueCompletionCheckpoint.ResultProperty, ExecutionQueuePublicSerialization.SanitizeJson(job.ResultJson));
        job.PayloadJson = "{\"otroDestino\":true}";
        await db.SaveChangesAsync();
        var handler = new MustNotExecuteHandler();
        var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var item = Assert.IsType<ExecutionQueueItemDto>(await new ExecutionQueueService(db).GetByInternalIdAsync(job.Id));
        var outcome = await dispatcher.ProcessAsync(item, new NoCompletionProgressRuntime(), default);
        Assert.False(outcome.Success); Assert.Equal(0, handler.Calls);
        Assert.NotNull(item.RetryBlockReason);
        Assert.NotNull(item.CancelBlockReason);
        job.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-20);
        job.LastHeartbeatAt = job.LastProgressAt = job.StartedAt = job.LockedUntil;
        await db.SaveChangesAsync();
        Assert.Equal(1, await ClosureQueue(db).RecoverStaleRunningItemsAsync());
        await db.Entry(job).ReloadAsync();
        Assert.Equal(ExecutionQueueStatuses.Failed, job.Status);
        Assert.Equal(ExecutionQueueCompletionCheckpoint.InvalidScopeMessage, job.ErrorMessage);
        Assert.Null(ExecutionQueueCompletionCheckpoint.Read(job.ResultJson, job.PublicId, job.JobType, job.EntityType, job.EntityId, job.PayloadJson));
        Assert.False(new ExecutionFailureClassifier().Classify(new RegistrationReservationException(-1,
            "SATAxis.ExecutionQueue.ModelRegistration", 1, 15000)).Retryable);
    }

    private static async Task<ExecutionQueueItem> CompletionJobAsync(SataxisDbContext db, long taskId)
    {
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            QueueName = ExecutionQueueNames.IamAccess, EntityType = nameof(AccessRemediationTask), EntityId = taskId,
            Status = ExecutionQueueStatuses.Running, Attempts = 1, MaxAttempts = 2,
            LockedByWorkerName = "worker-cierre", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
        db.Add(item); await db.SaveChangesAsync(); return item;
    }

    private static async Task CompleteWithoutExecutorAsync(SataxisDbContext db, long id)
    {
        var queue = ClosureQueue(db);
        var item = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-continuacion", TimeSpan.FromMinutes(10)));
        Assert.Equal(id, item.Id);
        var handler = new MustNotExecuteHandler();
        var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var result = await dispatcher.ProcessAsync(item, new NoCompletionProgressRuntime(), default);
        Assert.True(result.Success); Assert.Equal(0, handler.Calls);
        Assert.Equal(ExecutionQueueStatuses.Completed,
            (await queue.CompleteOwnedByInternalIdAsync(id, "worker-continuacion", result))!.Status);
    }

    private sealed class MustNotExecuteHandler : IExecutionQueueJobHandler
    {
        public bool IsFallback => false;
        public int Calls { get; private set; }
        public bool CanHandle(string jobType) => true;
        public Task<object> HandleAsync(ExecutionQueueJobContext context, CancellationToken cancellationToken)
        { Calls++; throw new InvalidOperationException("La continuación no debe volver a ejecutar la operación."); }
    }

    private sealed class NoCompletionProgressRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("El ejecutor ya terminó.");
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null)
            => throw new InvalidOperationException("El resultado no depende de otro callback de progreso.");
    }

    public class FailingCompletionContinuation : System.Reflection.DispatchProxy
    {
        public Func<Task> Continue { get; set; } = null!;
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
            => method?.Name == nameof(IApplicationConnectorAccountRecipientAccessService.ReevaluateUnusedRecipientsByInternalIdAsync)
                ? Continue() : throw new InvalidOperationException("Continuación de prueba no admitida.");
    }
}
