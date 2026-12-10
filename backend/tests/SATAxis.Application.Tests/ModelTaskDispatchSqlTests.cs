using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ModelTaskDispatchSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ModelDispatchRequiresItsOwnReasonAndPreservesTheOriginal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var actor = await ActorAsync(db);
        db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
        await db.SaveChangesAsync();
        foreach (var action in new[] { "Apply", "Schedule", "Retry" })
        {
            var item = TaskItem(action == "Retry"); db.Add(item); await db.SaveChangesAsync();
            var original = item.PayloadJson;
            var service = Service(db, actor);
            Assert.Equal(UseCaseHttpStatus.BadRequest, (await ApplyAsync(service, action, [item.PublicId])).Status);
            if (action == "Schedule")
            {
                var previousAvailability = item.AvailableAt;
                var previousVersion = item.RowVersion.ToArray();
                var past = DateTimeOffset.UtcNow.AddMinutes(-1).ToOffset(TimeSpan.FromHours(-3));
                var rejected = await service.ScheduleAsync(new([item.PublicId], past, "Fecha ya vencida"));
                Assert.Equal(UseCaseHttpStatus.BadRequest, rejected.Status);
                var unchanged = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == item.Id);
                Assert.Equal(ExecutionQueueStatuses.Paused, unchanged.Status);
                Assert.Equal(previousAvailability, unchanged.AvailableAt);
                Assert.Equal(previousVersion, unchanged.RowVersion);
            }
            Assert.Equal(ExecutionQueueStatuses.Paused, item.Status);
            Assert.Empty(await db.AuditLogs.Where(x => x.TargetEntityPublicId == item.PublicId).ToArrayAsync());
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(service, action, [item.PublicId], "Ventana autorizada")).Status);
            Assert.Equal(original, item.PayloadJson);
            Assert.Equal("Ventana autorizada", (await db.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == item.PublicId)).Justification);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RetryDispatchRejectsHistoricalStatesOperationalControlsReservationsAndStartedWork()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var actor = await ActorAsync(db);
        var cases = new[] { "Queued", "Scheduled", "Running", "Retry", "Completed", "Failed", "Cancelled", "Rejected",
            "PausaOperativa", "CancelaciónSolicitada", "Reserva", "IntentoAnterior", "InicioAnterior" };
        foreach (var state in cases)
        {
            var item = TaskItem(true);
            if (state is "PausaOperativa") item.PauseRequested = true;
            else if (state is "CancelaciónSolicitada") item.CancelRequested = true;
            else if (state is "Reserva") { item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5); item.LockedByWorkerName = "worker-reservado"; }
            else if (state is "IntentoAnterior") item.Attempts = 1;
            else if (state is "InicioAnterior") item.StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            else item.Status = state;
            db.Add(item); await db.SaveChangesAsync();
            var service = Service(db, actor);
            var projection = (await service.GetByIdAsync(item.PublicId))!;
            Assert.False(projection.DecisionCapability!.CanRetryDispatch, state);
            var before = JsonSerializer.Serialize(item);
            var rejected = await service.RetryDispatchAsync(item.PublicId);
            Assert.Equal(UseCaseHttpStatus.BadRequest, rejected.Status);
            Assert.Equal(before, JsonSerializer.Serialize(item));
        }
        Assert.Empty(await db.AuditLogs.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SchedulingAndRetryCannotDispatchTheSameProposalTwice(bool automatic, bool retryStartsFirst)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext();
        var actor = await ActorAsync(seed);
        var proposed = TaskItem(automatic);
        seed.Add(proposed);
        await seed.SaveChangesAsync();
        var snapshot = new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = proposed.Id, EntityType = nameof(BusinessApplication),
            Status = AccessChangeSnapshotStatuses.PendingExecution
        };
        seed.Add(snapshot);
        await seed.SaveChangesAsync();

        var scheduledAt = DateTimeOffset.UtcNow.AddHours(1);
        var bothOpen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var open = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var retry = RunAsync(retry: true);
        var schedule = RunAsync(retry: false);
        var responses = await Task.WhenAll(retry, schedule);

        Assert.Equal(automatic ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.BadRequest, responses[0].Status);
        Assert.Equal(automatic ? UseCaseHttpStatus.BadRequest : UseCaseHttpStatus.Ok, responses[1].Status);
        await using var verify = fixture.CreateContext();
        var current = await verify.ExecutionQueueItems.SingleAsync();
        Assert.Equal(proposed.PublicId, current.PublicId);
        Assert.Equal(automatic ? ExecutionQueueStatuses.Queued : ExecutionQueueStatuses.Scheduled, current.Status);
        Assert.Equal(0, current.Attempts);
        Assert.Null(current.StartedAt);
        if (!automatic) Assert.Equal(scheduledAt, current.AvailableAt);
        Assert.Equal(automatic ? AccessChangeSnapshotStatuses.PendingExecution : AccessChangeSnapshotStatuses.Scheduled,
            (await verify.AccessChangeEntitySnapshots.SingleAsync()).Status);
        Assert.Single(await verify.AuditLogs.Where(x => x.TargetEntityPublicId == proposed.PublicId).ToArrayAsync());

        async Task<UseCaseResponse> RunAsync(bool retry)
        {
            await using var connection = fixture.CreateContext();
            await connection.Database.OpenConnectionAsync(timeout.Token);
            if (Interlocked.Increment(ref open) == 2) bothOpen.TrySetResult();
            await bothOpen.Task.WaitAsync(timeout.Token);
            var service = Service(connection, actor);
            if (retry != retryStartsFirst) await firstStarted.Task.WaitAsync(timeout.Token);
            var pending = retry ? service.RetryDispatchAsync(proposed.PublicId, timeout.Token, "Recuperar el despacho")
                : service.ScheduleAsync(new([proposed.PublicId], scheduledAt, "Conservar la fecha propuesta"), timeout.Token);
            if (retry == retryStartsFirst) firstStarted.TrySetResult();
            return await pending;
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualAndAutomaticDispatchKeepTheWholeReceiptSnapshotCheckpointAndOriginalMode()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var actor = await ActorAsync(db);
        foreach (var action in new[] { "Apply", "Schedule", "Retry" })
        {
            var item = TaskItem(action == "Retry"); db.Add(item); await db.SaveChangesAsync();
            var snapshot = new AccessChangeEntitySnapshot { ExecutionQueueItemId = item.Id, EntityType = nameof(BusinessApplication),
                Status = AccessChangeSnapshotStatuses.Failed, ApplicationCheckpointJson = "{\"evidence\":\"checkpoint-durable\"}" };
            db.Add(snapshot); await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(Service(db, actor), action, [item.PublicId])).Status);
            Assert.Equal(action == "Schedule" ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued, item.Status);
            Assert.Equal(action == "Schedule" ? AccessChangeSnapshotStatuses.Scheduled : AccessChangeSnapshotStatuses.PendingExecution, snapshot.Status);
            Assert.Contains("checkpoint-durable", snapshot.ApplicationCheckpointJson);
            using var result = JsonDocument.Parse(item.ResultJson);
            var dispatch = result.RootElement.GetProperty("workerDispatch");
            Assert.Equal(action == "Retry" ? WorkerDispatchModes.AutomaticAfterApproval : WorkerDispatchModes.Manual,
                dispatch.GetProperty("mode").GetString());
            Assert.Equal(WorkerDispatchStatuses.Queued, dispatch.GetProperty("status").GetString());
            Assert.Equal(0, item.Attempts); Assert.Null(item.StartedAt);
        }
        Assert.Equal(3, await db.ExecutionQueueItems.CountAsync()); Assert.Equal(3, await db.AccessChangeEntitySnapshots.CountAsync());
        Assert.Equal(3, await db.AuditLogs.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DispatchAndItsAuditRollBackTogetherForEveryEntryPointAndWholeManualBatch()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using (var seed = fixture.CreateContext()) await ActorAsync(seed);
        foreach (var action in new[] { "Apply", "Schedule", "Retry" })
        {
            Guid[] ids;
            await using (var seed = fixture.CreateContext())
            {
                var items = Enumerable.Range(0, action == "Retry" ? 1 : 2).Select(_ => TaskItem(action == "Retry")).ToArray();
                seed.AddRange(items); await seed.SaveChangesAsync();
                seed.AddRange(items.Select(x => new AccessChangeEntitySnapshot { ExecutionQueueItemId = x.Id, EntityType = nameof(BusinessApplication),
                    Status = AccessChangeSnapshotStatuses.PendingExecution }));
                await seed.SaveChangesAsync(); ids = items.Select(x => x.PublicId).ToArray();
            }
            var before = await SnapshotAsync(fixture);
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(Service(db, null, new FailingAudit()), action, ids));
            Assert.Equal(before, await SnapshotAsync(fixture));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentWorkerClaimWinsWithoutBeingOverwrittenOrPartiallyDispatchingTheBatch()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using (var seed = fixture.CreateContext()) await ActorAsync(seed);
        foreach (var action in new[] { "Apply", "Schedule", "Retry" })
        {
            ExecutionQueueItem[] items;
            await using (var seed = fixture.CreateContext())
            {
                items = Enumerable.Range(0, action == "Retry" ? 1 : 2).Select(_ => TaskItem(action == "Retry")).ToArray();
                seed.AddRange(items); await seed.SaveChangesAsync();
                seed.AddRange(items.Select(x => new AccessChangeEntitySnapshot { ExecutionQueueItemId = x.Id, EntityType = nameof(BusinessApplication),
                    Status = AccessChangeSnapshotStatuses.PendingExecution })); await seed.SaveChangesAsync();
            }
            var target = items[^1]; var takeover = new WorkerClaimAtWrite(fixture, target.Id);
            await using (var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(takeover).Options))
                await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => ApplyAsync(Service(db), action, items.Select(x => x.PublicId).ToArray()));
            Assert.True(takeover.Claimed);
            await using var check = fixture.CreateContext();
            var current = await check.ExecutionQueueItems.SingleAsync(x => x.Id == target.Id);
            Assert.Equal(ExecutionQueueStatuses.Running, current.Status); Assert.Equal("worker-concurrente", current.LockedByWorkerName);
            Assert.Equal(42, current.ProgressPercent); Assert.NotNull(current.LastHeartbeatAt); Assert.NotNull(current.LockedUntil);
            if (items.Length > 1) Assert.Equal(ExecutionQueueStatuses.Paused, (await check.ExecutionQueueItems.SingleAsync(x => x.Id == items[0].Id)).Status);
            Assert.All(await check.AccessChangeEntitySnapshots.Where(x => items.Select(y => y.Id).Contains(x.ExecutionQueueItemId)).ToArrayAsync(),
                x => Assert.Equal(AccessChangeSnapshotStatuses.PendingExecution, x.Status));
            Assert.Empty(await check.AuditLogs.ToArrayAsync());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PreviouslyLoadedTasksAreRevalidatedAndIncompleteSelectionsNeverDispatchPartially()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var actor = await ActorAsync(db);
        foreach (var action in new[] { "Apply", "Schedule", "Retry" })
        {
            var item = TaskItem(action == "Retry"); db.Add(item); await db.SaveChangesAsync();
            var service = Service(db, actor); Assert.NotNull(await service.GetByIdAsync(item.PublicId));
            await using (var worker = fixture.CreateContext())
                await worker.ExecutionQueueItems.Where(x => x.Id == item.Id).ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, ExecutionQueueStatuses.Completed).SetProperty(x => x.FinishedAt, DateTimeOffset.UtcNow));
            Assert.Equal(UseCaseHttpStatus.BadRequest, (await ApplyAsync(service, action, [item.PublicId])).Status);
            Assert.Equal(ExecutionQueueStatuses.Completed, item.Status);
        }
        var valid = TaskItem(false); db.Add(valid); await db.SaveChangesAsync();
        foreach (var action in new[] { "Apply", "Schedule" })
        {
            Assert.Equal(UseCaseHttpStatus.BadRequest, (await ApplyAsync(Service(db, actor), action, [valid.PublicId, Guid.NewGuid()])).Status);
            Assert.Equal(ExecutionQueueStatuses.Paused, valid.Status);
        }
        Assert.Empty(await db.AuditLogs.ToArrayAsync());
    }

    private static ExecutionQueueItem TaskItem(bool automatic) => new()
    {
        JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, EntityType = nameof(BusinessApplication), OperationType = ExecutionOperationTypes.UpdateAttributes,
        Status = ExecutionQueueStatuses.Paused, PayloadJson = "{\"requiredApprovalCount\":0,\"reason\":\"Validación de despacho\"}",
        ResultJson = JsonSerializer.Serialize(new { workerDispatch = new { group = WorkerDispatchGroups.AccessModelChange,
            mode = automatic ? WorkerDispatchModes.AutomaticAfterApproval : WorkerDispatchModes.Manual,
            status = automatic ? WorkerDispatchStatuses.DispatchFailed : WorkerDispatchStatuses.WaitingManual,
            blockReason = automatic ? "Fallo de despacho de prueba" : "", policy = "Prueba", approvalCount = 0,
            requiredApprovalCount = 0, decidedAt = DateTimeOffset.UtcNow, canRetry = automatic } })
    };

    private static async Task<DispatchActor> ActorAsync(SataxisDbContext db)
    {
        var user = new SysUser { Username = "dispatch-review" }; var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(user, role); await db.SaveChangesAsync(); db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        return new(user.PublicId);
    }

    private static AccessChangeTaskApplicationService Service(SataxisDbContext db, ICurrentSysUserService? actor = null, IAuditWriter? audit = null)
        => new(db, actor ?? PartialUpdateSqlFixture.CurrentUser(), audit: audit ?? PartialUpdateSqlFixture.Audit(db));

    private static Task<UseCaseResponse> ApplyAsync(AccessChangeTaskApplicationService service, string action, Guid[] ids, string? reason = null) => action switch
    {
        "Apply" => service.ApplyNowAsync(new(ids, reason)), "Schedule" => service.ScheduleAsync(new(ids, DateTimeOffset.UtcNow.AddMinutes(30), reason)),
        "Retry" => service.RetryDispatchAsync(ids.Single(), operationReason: reason), _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private static async Task<string> SnapshotAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        return JsonSerializer.Serialize(new { Queue = await db.ExecutionQueueItems.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(),
            Snapshots = await db.AccessChangeEntitySnapshots.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(),
            Audit = await db.AuditLogs.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync() });
    }

    private sealed class WorkerClaimAtWrite(PartialUpdateSqlFixture fixture, long id) : SaveChangesInterceptor
    {
        public bool Claimed { get; private set; }
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Claimed || eventData.Context is null || !eventData.Context.ChangeTracker.Entries<ExecutionQueueItem>()
                .Any(x => x.Entity.Id == id && x.State == EntityState.Modified)) return result;
            Claimed = true;
            await using var worker = fixture.CreateContext(); using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await worker.ExecutionQueueItems.Where(x => x.Id == id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.Status, ExecutionQueueStatuses.Running).SetProperty(x => x.LockedByWorkerName, "worker-concurrente")
                .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10)).SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow)
                .SetProperty(x => x.ProgressPercent, 42), deadline.Token));
            return result;
        }
    }

    private sealed record DispatchActor(Guid Id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => Id; public string Username => "dispatch-review";
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Prueba de despacho"; public string CorrelationId => "dispatch-review";
        public string RequestPath => ""; public string HttpMethod => "";
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de prueba.");
    }
}
