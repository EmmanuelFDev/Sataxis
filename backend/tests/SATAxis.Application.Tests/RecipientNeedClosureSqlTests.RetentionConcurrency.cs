using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetentionConcurrentPageDeliveryDoesNotDeadlockOrReplaceItsCommittedCounters(bool sameRequest)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup, false);
        var (rootId, execution) = await StartRetentionReviewAsync(setup, seed);
        var secondRequest = sameRequest ? (rootId, execution) : await StartRetentionReviewAsync(setup, seed);
        var firstGate = new RetentionRegistrationGate(); var secondGate = new RetentionRegistrationGate();
        await using var firstDb = RetentionContext(fixture, firstGate);
        await using var secondDb = RetentionContext(fixture, secondGate);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var first = Service(firstDb).ReviewUnusedRecipientsPageAsync(execution, deadline.Token);
        var second = Service(secondDb).ReviewUnusedRecipientsPageAsync(secondRequest.Item2, deadline.Token);
        try
        {
            await Task.WhenAll(firstGate.Entered.Task, secondGate.Entered.Task).WaitAsync(TimeSpan.FromSeconds(10));
            firstGate.Release.TrySetResult(); secondGate.Release.TrySetResult();
            await Task.WhenAll(first, second);
        }
        finally { firstGate.Release.TrySetResult(); secondGate.Release.TrySetResult(); deadline.Cancel(); }
        await using var verify = fixture.CreateContext();
        var checkpoint = RecipientRetentionReviewCheckpoint.Read((await verify.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == rootId)).ResultJson)!;
        if (sameRequest) { Assert.Equal(1, checkpoint.Reviewed); Assert.Equal(1, checkpoint.Retired); Assert.Equal(0, checkpoint.Omitted); }
        else
        {
            var other = RecipientRetentionReviewCheckpoint.Read((await verify.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == secondRequest.Item1)).ResultJson)!;
            Assert.Equal(2, checkpoint.Reviewed + other.Reviewed);
            Assert.Equal(1, checkpoint.Retired + other.Retired); Assert.Equal(1, checkpoint.Omitted + other.Omitted);
        }
        Assert.Equal(sameRequest ? 1 : 2, await verify.ExecutionQueueItemLogs.CountAsync(x =>
            (x.ExecutionQueueItemId == rootId || x.ExecutionQueueItemId == secondRequest.Item1) && x.Message.StartsWith("Revisión de")));
        Assert.Single(await verify.AuditLogs.ToArrayAsync());
    }

    [Theory]
    [InlineData("Heartbeat")]
    [InlineData("LeaseLost")]
    [InlineData("Cancel")]
    [InlineData("Pause")]
    [InlineData("AuditFailure")]
    public async Task RetentionPageKeepsCommittedWorkAndRecoversAnInterruptedItem(string interruption)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup, false);
        var secondLink = await AddEmptyRetentionRecipientAsync(setup, seed, "SEGUNDO");
        var (rootId, execution) = await StartRetentionReviewAsync(setup, seed);
        var gate = new RetentionAuditGate(2, interruption == "AuditFailure");
        await using var worker = RetentionContext(fixture, gate);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await using var services = new ServiceCollection().AddScoped(_ => fixture.CreateContext())
            .AddScoped<IExecutionQueueService>(provider => new ExecutionQueueService(provider.GetRequiredService<SataxisDbContext>()))
            .BuildServiceProvider();
        await using var runtime = new ExecutionQueueJobRuntime(services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExecutionQueueJobRuntime>.Instance, rootId, execution.LockedByWorkerName!, TimeSpan.FromMinutes(5), 1, 1, deadline.Token);
        Task reviewing = interruption is "Cancel" or "Pause"
            ? new AccountRecipientRetentionReviewQueueJobHandler(Service(worker)).HandleAsync(new(execution, QueuePayload.Parse(execution.PayloadJson), runtime), deadline.Token)
            : Service(worker).ReviewUnusedRecipientsPageAsync(execution, deadline.Token);
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var operational = fixture.CreateContext();
            using var heartbeatDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var queue = new ExecutionQueueService(operational);
            await queue.HeartbeatByInternalIdAsync(rootId, execution.LockedByWorkerName!, TimeSpan.FromMinutes(10), heartbeatDeadline.Token);
            await queue.UpdateOwnedProgressByInternalIdAsync(rootId, execution.LockedByWorkerName!, TimeSpan.FromMinutes(10),
                new(ProgressPercent: 42, ProgressMessage: "Progreso durante la revisión de un vínculo"), heartbeatDeadline.Token);
            Assert.False(reviewing.IsCompleted);
            if (interruption == "LeaseLost")
                await operational.ExecutionQueueItems.Where(x => x.Id == rootId).ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Attempts, 2).SetProperty(x => x.LockedByWorkerName, "worker-recuperado"));
            else if (interruption == "Cancel")
                await operational.ExecutionQueueItems.Where(x => x.Id == rootId).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.CancelRequested, true));
            else if (interruption == "Pause")
                await operational.ExecutionQueueItems.Where(x => x.Id == rootId).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.PauseRequested, true));
            gate.Release.TrySetResult();
            if (interruption == "Heartbeat") await reviewing;
            else
            {
                var failure = await Record.ExceptionAsync(() => reviewing);
                Assert.NotNull(failure);
                if (interruption is "Cancel" or "Pause") Assert.IsType<ExecutionQueueControlRequestedException>(failure);
            }
        }
        finally { gate.Release.TrySetResult(); deadline.Cancel(); }
        await using var verify = fixture.CreateContext();
        var root = await verify.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == rootId);
        var checkpoint = RecipientRetentionReviewCheckpoint.Read(root.ResultJson)!;
        Assert.Equal(42, root.ProgressPercent);
        Assert.Equal(interruption == "Heartbeat" ? 2 : 1, checkpoint.Reviewed);
        Assert.Equal(checkpoint.Reviewed, checkpoint.Retired);
        Assert.Equal(interruption == "Heartbeat", await verify.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == secondLink).Select(x => x.IsDeleted).SingleAsync());
        Assert.Equal(checkpoint.Reviewed, await verify.AuditLogs.CountAsync());
        Assert.Equal(checkpoint.Reviewed, await verify.ExecutionQueueItemLogs.CountAsync(x => x.ExecutionQueueItemId == rootId && x.Message.StartsWith("Revisión de")));
        if (interruption is "Cancel" or "Pause")
        {
            var stopped = await ClosureQueue(verify).CompleteOwnedByInternalIdAsync(rootId, execution.LockedByWorkerName!,
                new(false, root.ResultJson, "La revisión recibió una interrupción.", ErrorCode: "EXECUTION_CONTROL_REQUESTED") { ExpectedAttempt = 1 });
            Assert.Equal(interruption == "Cancel" ? ExecutionQueueStatuses.Cancelled : ExecutionQueueStatuses.Paused, stopped!.Status);
            if (interruption == "Pause")
            {
                await ClosureQueue(verify).ResumeByInternalIdAsync(rootId, "Continuar la revisión pausada");
                var claimed = (await new ExecutionQueueService(verify).ClaimNextAsync("worker-reanudado", TimeSpan.FromMinutes(5)))!;
                Assert.Equal(rootId, claimed.Id);
                Assert.Equal(2, (await Service(verify).ReviewUnusedRecipientsPageAsync(claimed)).Retired);
            }
        }
        if (interruption is "LeaseLost" or "AuditFailure")
        {
            await using var recovered = fixture.CreateContext();
            var current = (await new ExecutionQueueService(recovered).GetByInternalIdAsync(rootId))!;
            var resumed = await Service(recovered).ReviewUnusedRecipientsPageAsync(current);
            Assert.Equal(2, resumed.Reviewed); Assert.Equal(2, resumed.Retired);
            Assert.Equal(2, (await Service(recovered).ReviewUnusedRecipientsPageAsync(current)).Reviewed);
        }
    }

    [Theory]
    [InlineData("Identity")]
    [InlineData("Resource")]
    [InlineData("CurrentNeed")]
    [InlineData("FutureNeed")]
    [InlineData("Keep")]
    public async Task RetentionReviewSeesConcurrentModelAndPolicyChangesAfterItsReservation(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup, false);
        var (_, execution) = await StartRetentionReviewAsync(setup, seed);
        var gate = new RetentionRegistrationGate();
        await using var reviewer = RetentionContext(fixture, gate);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var reviewing = Service(reviewer).ReviewUnusedRecipientsPageAsync(execution, deadline.Token);
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var editor = fixture.CreateContext();
            await editor.Database.OpenConnectionAsync(deadline.Token);
            using var writeDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await SataxisEfTransaction.ExecuteAsync(editor, async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(editor, token);
                switch (change)
                {
                    case "Identity": (await editor.AccountTechnicalConnections.SingleAsync(token)).ExternalAccountId = "identidad-cambiada"; break;
                    case "Resource": (await editor.TechnicalAccessResources.SingleAsync(token)).ExternalReference = "recurso-cambiado"; break;
                    case "CurrentNeed": await AddNeedAsync(editor, seed, DateTimeOffset.UtcNow.AddDays(-1)); break;
                    case "FutureNeed": await AddNeedAsync(editor, seed, DateTimeOffset.UtcNow.AddDays(4)); break;
                    case "Keep": editor.SystemParameters.Add(new() { Key = AccountRecipientRetentionPolicy.ParameterKey, Value = "Keep" }); break;
                }
                await editor.SaveChangesAsync(token);
            }, writeDeadline.Token, System.Data.IsolationLevel.Serializable);
            gate.Release.TrySetResult();
            var result = await reviewing;
            Assert.Equal(0, result.Retired); Assert.Equal(1, result.Retained + result.PendingVerification);
        }
        finally { gate.Release.TrySetResult(); deadline.Cancel(); }
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "ApplicationConnectorAccountRecipientRetired").ToArrayAsync());
    }

    private static SataxisDbContext RetentionContext(PartialUpdateSqlFixture fixture, params IInterceptor[] interceptors)
        => new(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(interceptors).Options);

    [Fact]
    public async Task RetentionDispatcherControlPreservesTheCommittedCursorFromANewerPage()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup, false);
        await AddEmptyRetentionRecipientAsync(setup, seed, "CURSOR");
        var (rootId, original) = await StartRetentionReviewAsync(setup, seed);
        var page = await Service(setup).ReviewUnusedRecipientsPageAsync(original);
        Assert.Equal(2, page.Retired);
        await using var operational = fixture.CreateContext();
        var queue = ClosureQueue(operational);
        await queue.UpdateOwnedProgressByInternalIdAsync(rootId, original.LockedByWorkerName!, TimeSpan.FromMinutes(5),
            new(ProgressPercent: 80, ProgressCurrent: 2, ProgressTotal: 2));
        await queue.PauseByInternalIdAsync(rootId, "Pausa posterior a la página confirmada");
        await using var services = new ServiceCollection().AddScoped(_ => fixture.CreateContext())
            .AddScoped<IExecutionQueueService>(provider => new ExecutionQueueService(provider.GetRequiredService<SataxisDbContext>()))
            .BuildServiceProvider();
        await using var runtime = new ExecutionQueueJobRuntime(services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExecutionQueueJobRuntime>.Instance, rootId, original.LockedByWorkerName!, TimeSpan.FromMinutes(5), 1, 1, default);
        var dispatcher = new ExecutionQueueJobDispatcher([new AccountRecipientRetentionReviewQueueJobHandler(Service(setup))],
            new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var completion = await dispatcher.ProcessAsync(original, runtime, default);
        Assert.Equal("EXECUTION_CONTROL_REQUESTED", completion.ErrorCode);
        await queue.CompleteOwnedByInternalIdAsync(rootId, original.LockedByWorkerName!, completion with { ExpectedAttempt = original.Attempts });
        operational.ChangeTracker.Clear();
        var saved = await operational.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == rootId);
        Assert.Equal(ExecutionQueueStatuses.Paused, saved.Status);
        var checkpoint = RecipientRetentionReviewCheckpoint.Read(saved.ResultJson);
        Assert.NotNull(checkpoint); Assert.Equal(2, checkpoint.Reviewed); Assert.Equal(2, checkpoint.Retired);
        await queue.ResumeByInternalIdAsync(rootId, "Continuar desde el cursor confirmado");
        var claimed = (await queue.ClaimNextAsync("worker-cursor", TimeSpan.FromMinutes(5)))!;
        Assert.Equal(rootId, claimed.Id); Assert.Equal(2, claimed.ProgressCurrent);
        Assert.Equal(2, (await Service(operational).ReviewUnusedRecipientsPageAsync(claimed)).Reviewed);
        Assert.Equal(2, await operational.ExecutionQueueItemLogs.CountAsync(x => x.ExecutionQueueItemId == rootId && x.Message.StartsWith("Revisión de")));
    }

    [Fact]
    public async Task RetentionConcurrentChildCompletionsKeepBothResultsAndFinishTheWholeReview()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        await setup.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var first = await SeedAsync(setup, false, nativeSql: true);
        var second = await SeedAsync(setup, false, nativeSql: true);
        foreach (var seed in new[] { first, second })
            await AddUnobservedSqlTargetAsync(setup, seed, false,
                await setup.TechnicalPermissions.Where(x => x.Id == seed.AccessId).Select(x => x.AccessMechanismId).SingleAsync());
        var queue = new ExecutionQueueService(setup);
        var receipt = (await AccountRecipientRetentionReviewService.QueueAsync(setup, queue,
            await setup.Connectors.Select(x => x.Id).ToArrayAsync(), default))!;
        var root = await setup.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.Id);
        root.Status = ExecutionQueueStatuses.Running; root.Attempts = 1; root.LockedByWorkerName = "worker-dos-cuentas";
        root.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5); await setup.SaveChangesAsync();
        var page = await Service(setup).ReviewUnusedRecipientsPageAsync((await queue.GetByInternalIdAsync(root.Id))!);
        Assert.Equal(2, page.PendingVerification);
        await queue.CompleteOwnedByInternalIdAsync(root.Id, root.LockedByWorkerName, new(true, page.CheckpointJson));
        var queries = await setup.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification)
            .OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync();
        Assert.Equal(2, queries.Length);
        await using var firstWorker = fixture.CreateContext(); await using var secondWorker = fixture.CreateContext();
        var completed = await Task.WhenAll(RunClosureQueryAsync(firstWorker, queries[0]), RunClosureQueryAsync(secondWorker, queries[1]));
        Assert.All(completed, result => Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ErrorMessage));
        await using var verify = fixture.CreateContext();
        var final = (await RecipientRetentionReviewQuery.ReadAsync(verify, receipt.Id, 1, 10, default))!;
        Assert.True(final.IsFinal); Assert.Equal(2, final.Retired); Assert.Equal(0, final.PendingVerification);
        Assert.Equal(2, final.Total); Assert.All(final.Items, entry => Assert.Equal("Retired", entry.Outcome));
        Assert.Equal(2, await verify.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().CountAsync(x => x.IsDeleted));
    }

    private static async Task<(long RootId, ExecutionQueueItemDto Execution)> StartRetentionReviewAsync(SataxisDbContext db, Seed seed)
    {
        var connectorId = await db.AccountTechnicalConnections.Where(x => x.Id == seed.RelationId).Select(x => x.ConnectorId).SingleAsync();
        var queue = new ExecutionQueueService(db);
        var receipt = (await AccountRecipientRetentionReviewService.QueueAsync(db, queue, [connectorId], default))!;
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.Id);
        root.Status = ExecutionQueueStatuses.Running; root.Attempts = 1; root.LockedByWorkerName = "worker-revision";
        root.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5); await db.SaveChangesAsync();
        return (root.Id, (await queue.GetByInternalIdAsync(root.Id))!);
    }

    private static async Task<long> AddEmptyRetentionRecipientAsync(SataxisDbContext db, Seed seed, string code)
    {
        var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == seed.RelationId);
        var app = new BusinessApplication { Code = code, Name = "Aplicación " + code };
        db.Add(app); await db.SaveChangesAsync();
        var target = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = relation.ConnectorId };
        db.Add(target); await db.SaveChangesAsync();
        var link = new ApplicationConnectorAccountRecipient { PersonId = seed.PersonId,
            BusinessApplicationConnectorId = target.Id, AccountTechnicalConnectionId = relation.Id };
        db.Add(link); await db.SaveChangesAsync(); return link.Id;
    }

    private sealed class RetentionRegistrationGate : DbCommandInterceptor
    {
        private int _entered;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("N'SATAxis.ExecutionQueue.ModelRegistration'", StringComparison.Ordinal)
                && Interlocked.Exchange(ref _entered, 1) == 0)
            { Entered.TrySetResult(); await Release.Task.WaitAsync(cancellationToken); }
            return result;
        }
    }

    private sealed class RetentionAuditGate(int auditNumber, bool failAfterRelease = false) : SaveChangesInterceptor
    {
        private int _audits;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<AuditLog>().Any(x => x.State == EntityState.Added)
                && Interlocked.Increment(ref _audits) == auditNumber)
            {
                Entered.TrySetResult(); await Release.Task.WaitAsync(cancellationToken);
                if (failAfterRelease) throw new InvalidOperationException("Fallo de persistencia de auditoría inyectado en la base aislada.");
            }
            return result;
        }
    }
}
