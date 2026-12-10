using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueRemediationCancellationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CancellingUnstartedWorkCancelsOnlyItsPendingTaskAndRollsBackIfWorkerClaimsSql()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var status in new[] { ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Paused })
        {
            await using var db = fixture.CreateContext();
            var (task, item) = await SeedAsync(db, status);
            var service = new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser(), PartialUpdateSqlFixture.Audit(db));
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await service.CancelAsync(item.PublicId, "Cancelación de prueba"))!.Status);
            await using var verify = fixture.CreateContext();
            var saved = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
            Assert.Equal(AccessRemediationStatuses.Cancelled, saved.Status);
            Assert.Null(saved.ExecutedAt);
            Assert.Null(saved.VerifiedAt);
            Assert.Single(await verify.AuditLogs.Where(x => x.TargetEntityPublicId == task.PublicId).ToListAsync());
        }
        await using (var db = fixture.CreateContext())
        {
            var (task, item) = await SeedAsync(db, ExecutionQueueStatuses.Queued);
            var newer = new ExecutionQueueItem { EntityId = task.Id, EntityType = nameof(AccessRemediationTask),
                JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Queued };
            db.Add(newer);
            await db.SaveChangesAsync();
            await new ExecutionQueueService(db).CancelAsync(item.PublicId, "Cancelar envío histórico");
            await using var verify = fixture.CreateContext();
            Assert.Equal(AccessRemediationStatuses.PendingExecution, (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
            Assert.Equal(ExecutionQueueStatuses.Queued, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == newer.Id)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var (task, item) = await SeedAsync(db, ExecutionQueueStatuses.Failed);
            item.Attempts = 1;
            item.ResultJson = "{\"externalMutationStarted\":true}";
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ExecutionQueueService(db).CancelAsync(item.PublicId, "No ocultar efectos externos"));
            await using var verify = fixture.CreateContext();
            Assert.Equal(AccessRemediationStatuses.PendingExecution, (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
            Assert.Equal(ExecutionQueueStatuses.Failed, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id)).Status);
        }
        long taskId;
        long itemId;
        await using (var seed = fixture.CreateContext())
        {
            var (task, item) = await SeedAsync(seed, ExecutionQueueStatuses.Queued);
            taskId = task.Id;
            itemId = item.Id;
        }
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new WorkerTakeover(fixture.Options, itemId)).Options;
        await using (var cancel = new SataxisDbContext(options))
        {
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => new ExecutionQueueService(cancel)
                .CancelByInternalIdAsync(itemId, "Carrera con el Worker"));
        }
        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal(AccessRemediationStatuses.PendingExecution, (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == taskId)).Status);
            Assert.Equal(ExecutionQueueStatuses.Running, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == itemId)).Status);
        }
    }

    private static async Task<(AccessRemediationTask Task, ExecutionQueueItem Item)> SeedAsync(SataxisDbContext db, string status)
    {
        var task = new AccessRemediationTask { TaskNumber = Guid.NewGuid().ToString("N"),
            RemediationType = "GovernedApplicationConnectorAccountRecipientSynchronization", Status = AccessRemediationStatuses.PendingExecution };
        db.Add(task);
        await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = status };
        db.Add(item);
        await db.SaveChangesAsync();
        return (task, item);
    }

    private sealed class WorkerTakeover(DbContextOptions<SataxisDbContext> options, long itemId) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await using var worker = new SataxisDbContext(options);
            await worker.ExecutionQueueItems.Where(x => x.Id == itemId).ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, ExecutionQueueStatuses.Running).SetProperty(x => x.Attempts, 1), cancellationToken);
            return result;
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task LostLeasePreservesOutcomeWithoutRepeatingAccess(bool verified, bool cancel, bool throughClaim)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (task, item, _) = await SeedAsync(db);
        item.Status = ExecutionQueueStatuses.Running; item.Attempts = 1; item.MaxAttempts = 3;
        item.LockedByWorkerName = "worker-terminado"; item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-10);
        item.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-10); item.StartedAt = item.LastHeartbeatAt;
        item.CancelRequested = cancel;
        task.Status = verified ? AccessRemediationStatuses.Verified : AccessRemediationStatuses.Running;
        // Un resultado anterior seguro no acredita la fase del intento perdido.
        task.ResultSummary = verified ? "{\"externalMutationStarted\":true,\"verified\":true}"
            : "{\"externalMutationStarted\":false}";
        if (verified) task.ExecutedAt = task.VerifiedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new ExecutionQueueService(db);
        if (throughClaim) Assert.Null(await service.ClaimNextAsync("worker-nuevo", TimeSpan.FromMinutes(1)));
        else Assert.Equal(1, await service.RecoverStaleRunningItemsAsync());
        db.ChangeTracker.Clear();
        var saved = await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
        Assert.Equal(verified ? ExecutionQueueStatuses.Retry : ExecutionQueueStatuses.Failed, saved.Status);
        Assert.Equal(1, saved.Attempts); Assert.Null(saved.LockedUntil); Assert.Empty(saved.LockedByWorkerName);
        var currentTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        Assert.Equal(verified ? AccessRemediationStatuses.Verified : AccessRemediationStatuses.Failed, currentTask.Status);
        if (verified)
        {
            var outcome = Assert.IsType<CompleteExecutionQueueItemRequest>(ExecutionQueueCompletionCheckpoint.Read(
                saved.ResultJson, saved.PublicId, saved.JobType, saved.EntityType, saved.EntityId, saved.PayloadJson));
            Assert.False(saved.CancelRequested);
            saved.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1); await db.SaveChangesAsync();
            var claimed = Assert.IsType<ExecutionQueueItemDto>(await service.ClaimNextAsync("worker-cierre", TimeSpan.FromMinutes(1)));
            Assert.Equal(saved.Id, claimed.Id);
            var completed = await service.CompleteOwnedByInternalIdAsync(saved.Id, "worker-cierre", outcome with { ExpectedAttempt = claimed.Attempts });
            Assert.Equal(ExecutionQueueStatuses.Completed, completed!.Status);
        }
        if (!verified)
        {
            Assert.True(AccessRemediationExecutionPolicy.HasPossibleExternalMutation(1, currentTask.ResultSummary));
            Assert.Contains("previousResult", currentTask.ResultSummary);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RetryByInternalIdAsync(saved.Id));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task LateControlPreservesVerifiedOrUncertainOutcome(bool pause, bool uncertain)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (task, item, _) = await SeedAsync(db);
        item.Status = ExecutionQueueStatuses.Running; item.Attempts = 1;
        item.LockedByWorkerName = "worker-prueba"; item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(1);
        item.CancelRequested = !pause; item.PauseRequested = pause;
        task.Status = uncertain ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Verified;
        task.ResultSummary = "{\"externalMutationStarted\":true,\"origen\":\"resultado persistido\"}";
        if (!uncertain) { task.ExecutedAt = DateTimeOffset.UtcNow; task.VerifiedAt = task.ExecutedAt; }
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        // El dispatcher recibió el control después del cierre de negocio y perdió su retorno.
        var result = await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(item.Id, "worker-prueba",
            new(false, "{\"errorCode\":\"EXECUTION_CONTROL_REQUESTED\"}", "Control solicitado"));
        Assert.Equal(uncertain ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Completed, result!.Status);
        Assert.Contains("resultado persistido", result.ResultJson);
        Assert.Null(result.LockedUntil); Assert.Equal(string.Empty, result.LockedByWorkerName);
        db.ChangeTracker.Clear();
        Assert.Equal(task.Status, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BeforeMutationControlAllowsHeartbeatInsideOpenBusinessTransaction(bool pause)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (task, item, _) = await SeedAsync(db);
        item.Status = ExecutionQueueStatuses.Running; item.Attempts = 1;
        item.LockedByWorkerName = "worker-prueba"; item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(1);
        await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var owner = new ExecutionQueueEvidenceContext(item.Id, item.PublicId, 1, item.CorrelationId);
        var service = new AccessImpactService(db, null!, null!, null!);
        await service.EnsureExternalMutationAllowedAsync(owner, task.Id, CancellationToken.None);
        await using (var writer = fixture.CreateContext())
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await writer.ExecutionQueueItems.Where(x => x.Id == item.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.CancelRequested, !pause).SetProperty(x => x.PauseRequested, pause)
                .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(2)), deadline.Token);
        }
        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            service.EnsureExternalMutationAllowedAsync(owner, task.Id, CancellationToken.None));
        Assert.Equal("EXECUTION_CONTROL_REQUESTED", failure.ErrorCode);
        Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(failure.ResultJson));
        });
    }

    [Fact]
    public async Task CancellationClosesTaskPreservesFindingAndDoesNotOverwriteLaterExecution()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (task, item, deviation) = await SeedAsync(db);
        var service = new ExecutionQueueService(db);
        await service.CancelAsync(item.PublicId, "Prueba de cancelación antes del envío");
        db.ChangeTracker.Clear();
        Assert.Equal(AccessRemediationStatuses.Cancelled, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
        var finding = await db.AccessDeviations.SingleAsync(x => x.Id == deviation.Id);
        // La tarea cancelada ya no es una remediación activa; el hallazgo sigue abierto.
        Assert.Equal(AccessDeviationStatuses.Open, finding.Status);
        Assert.False(finding.IsDeleted);
        Assert.Equal(deviation.PublicId, finding.PublicId);
        Assert.Equal(deviation.Description, finding.Description);
        var cancelled = await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, cancelled.Status);
        Assert.Equal(0, cancelled.Attempts);
        Assert.Null(cancelled.StartedAt);
        Assert.Null(cancelled.LockedUntil);
        var count = await db.ExecutionQueueItemLogs.CountAsync();
        await service.CancelAsync(item.PublicId, "No repetir la transición");
        Assert.Equal(count, await db.ExecutionQueueItemLogs.CountAsync());

        // Una reapertura y despacho posteriores no se cancelan al repetir el comando histórico.
        var currentTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        currentTask.Status = AccessRemediationStatuses.PendingExecution;
        var newer = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Queued };
        db.Add(newer);
        await db.SaveChangesAsync();
        await service.CancelAsync(item.PublicId, "Cancelación histórica");
        db.ChangeTracker.Clear();
        Assert.Equal(AccessRemediationStatuses.PendingExecution, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Queued, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == newer.Id)).Status);

        currentTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        currentTask.Status = AccessRemediationStatuses.Failed;
        currentTask.ResultSummary = "{\"externalMutationStarted\":true}";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CancelAsync(newer.PublicId, "No ocultar efecto externo"));
        db.ChangeTracker.Clear();
        Assert.Equal(AccessRemediationStatuses.Failed, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Queued, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == newer.Id)).Status);
    }

    [Fact]
    public async Task ConcurrentWorkerClaimRollsBackTaskCancellationWithQueueRowVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var cancellation = fixture.CreateContext();
        var (task, item, _) = await SeedAsync(cancellation);
        // Otra conexión toma la reserva después de la lectura del operador.
        await using (var worker = fixture.CreateContext())
        {
            var claimed = await worker.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
            claimed.Status = ExecutionQueueStatuses.Running;
            claimed.Attempts = 1;
            claimed.LockedByWorkerName = "worker-carrera-controlada";
            claimed.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(1);
            await worker.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            new ExecutionQueueService(cancellation).CancelAsync(item.PublicId, "No cancelar una lectura obsoleta"));
        await using var verification = fixture.CreateContext();
        Assert.Equal(AccessRemediationStatuses.PendingExecution, (await verification.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Running, (await verification.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id)).Status);
        Assert.Empty(await verification.ExecutionQueueItemLogs.ToArrayAsync());
    }

    private static async Task<(AccessRemediationTask, ExecutionQueueItem, AccessDeviation)> SeedAsync(SataxisDbContext db)
    {
        var deviation = new AccessDeviation { DeviationNumber = "CANCEL-DEV", Status = AccessDeviationStatuses.PendingRemediation };
        db.Add(deviation);
        await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "CANCEL-TASK", AccessDeviationId = deviation.Id,
            Status = AccessRemediationStatuses.PendingExecution, IsDryRunOnly = false };
        db.Add(task);
        await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Queued };
        db.Add(item);
        await db.SaveChangesAsync();
        return (task, item, deviation);
    }
}
