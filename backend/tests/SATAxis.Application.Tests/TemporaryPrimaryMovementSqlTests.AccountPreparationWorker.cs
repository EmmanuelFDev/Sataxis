using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.Scheduling;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task HostedWorkerRevalidatesAccountWaitAfterDependencyAndHonorsGlobalPause()
        => LogicalAccountPreparationsWaitAndRevalidateWithoutManualSelection(false, "WorkerReal", alreadyClaimed: true);

    private static async Task RunHostedAccountWaitAsync(PartialUpdateSqlFixture fixture, LogicalAccountAutomationResult initial,
        ExecutionQueueItemDto waiting, ICurrentSysUserService actor)
    {
        long[] initialRecipients;
        await using (var db = fixture.CreateContext())
        {
            initialRecipients = await db.ApplicationConnectorAccountRecipients.Where(x => !x.IsDeleted).Select(x => x.Id).ToArrayAsync();
            foreach (var setting in new[] { ("ExecutionQueuePaused", "true"), ("ExecutionQueueWorkerThreads", "1"), ("ExecutionQueuePollingSeconds", "1") })
            {
                var row = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == setting.Item1);
                if (row is null) db.Add(new SystemParameter { Key = setting.Item1, Value = setting.Item2 });
                else row.Value = setting.Item2;
            }
            await db.SaveChangesAsync();
        }
        var services = new ServiceCollection(); services.AddLogging();
        services.AddSingleton(fixture.Options); services.AddScoped<SataxisDbContext>();
        services.AddScoped<IExecutionQueueService>(provider => new ExecutionQueueService(provider.GetRequiredService<SataxisDbContext>()));
        services.AddScoped<IRuntimeDatabaseReadinessService, RuntimeDatabaseReadinessService>();
        // No hay agenda en este escenario; no se sustituye ningún componente del recorrido probado.
        services.AddSingleton<IScheduledExecutionCoordinator, NoScheduledAccountWaitWork>();
        services.AddScoped<IExecutionQueueJobDispatcher>(provider => new ExecutionQueueJobDispatcher([
            new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!,
                accountModels: WaitingPreparationModel(provider.GetRequiredService<SataxisDbContext>()))
        ], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance));
        using var provider = services.BuildServiceProvider();
        var log = new AccountWaitWorkerLog();
        using var worker = new ExecutionQueueWorker(provider, log);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        async Task UntilAsync(Func<SataxisDbContext, Task<bool>> condition)
        {
            while (true)
            {
                await using var check = fixture.CreateContext();
                if (await condition(check)) return;
                Assert.False(worker.ExecuteTask?.IsFaulted == true, worker.ExecuteTask?.Exception?.ToString());
                Assert.False(deadline.IsCancellationRequested, "El Worker no completó el recorrido en la base temporal. " + log.Messages);
                await Task.Delay(100);
            }
        }
        await worker.StartAsync(default);
        try
        {
            await UntilAsync(db => db.WorkerNodes.AnyAsync(x => x.WorkerName.Contains("SATAxisWorker") && x.Status == "Paused"));
            await using (var check = fixture.CreateContext())
            {
                Assert.Equal(1, (await check.ExecutionQueueItems.SingleAsync(x => x.Id == waiting.Id)).Attempts);
                var workflow = await check.ApprovalWorkflows.SingleAsync(x => x.SourceId == initial.ApprovalTaskId);
                var tasks = new AccessChangeTaskApplicationService(check, actor);
                Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.ApproveAsync(initial.ApprovalTaskId!.Value,
                    new("Autorizar sólo el primer vínculo de la prueba del Worker", workflow.PublicId))).Status);
                Assert.Equal(0, (await check.ExecutionQueueItems.SingleAsync(x => x.PublicId == initial.ApprovalTaskId)).Attempts);
                // Exclusivamente la base temporal. La pausa de SATAxis instalada no se toca.
                await check.SystemParameters.Where(x => x.Key == "ExecutionQueuePaused").ExecuteUpdateAsync(set => set.SetProperty(x => x.Value, "false"));
            }
            await UntilAsync(db => db.ExecutionQueueItems.AnyAsync(x => x.Id == waiting.Id && x.Status == ExecutionQueueStatuses.Completed));
            await using var final = fixture.CreateContext();
            await final.SystemParameters.Where(x => x.Key == "ExecutionQueuePaused").ExecuteUpdateAsync(set => set.SetProperty(x => x.Value, "true"));
            var saved = await final.ExecutionQueueItems.SingleAsync(x => x.Id == waiting.Id);
            var outcome = JsonSerializer.Deserialize<LogicalAccountAutomationResult>(saved.ResultJson)!;
            Assert.Equal("AwaitingAccountApplication", outcome.Outcome);
            Assert.NotEqual(initial.ApprovalTaskId, outcome.ApprovalTaskId);
            Assert.Equal(2, saved.Attempts); Assert.Equal(waiting.MaxAttempts, saved.MaxAttempts);
            Assert.Equal(ExecutionQueueStatuses.Completed, (await final.ExecutionQueueItems.SingleAsync(x => x.PublicId == initial.ApprovalTaskId)).Status);
            Assert.NotNull(ExecutionQueueCompletionCheckpoint.Read(saved.ResultJson, saved.PublicId, saved.JobType, saved.EntityType, saved.EntityId, saved.PayloadJson));
            Assert.Single(await final.Accounts.ToArrayAsync());
            var recipients = await final.ApplicationConnectorAccountRecipients.Where(x => !x.IsDeleted).Select(x => x.Id).ToArrayAsync();
            Assert.Equal(initialRecipients.Length + 1, recipients.Length);
            Assert.All(initialRecipients, id => Assert.Contains(id, recipients));
            Assert.False(await final.AccessRemediationTasks.AnyAsync(x => x.TechnicalRoleId != null || x.TechnicalPermissionId != null));
            Assert.False(log.HasErrors, log.Messages);
        }
        finally
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await worker.StopAsync(stop.Token);
        }
    }

    private sealed class NoScheduledAccountWaitWork : IScheduledExecutionCoordinator
    {
        public Task<int> EnqueueDueAsync(DateTimeOffset now, CancellationToken ct = default) => Task.FromResult(0);
    }

    private sealed class AccountWaitWorkerLog : ILogger<ExecutionQueueWorker>
    {
        private readonly List<string> _messages = [];
        public bool HasErrors { get; private set; }
        public string Messages { get { lock (_messages) return string.Join(Environment.NewLine, _messages); } }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? error, Func<TState, Exception?, string> format)
        {
            lock (_messages) { if (level >= LogLevel.Error) HasErrors = true; _messages.Add(format(state, error) + (error is null ? "" : " " + error)); }
        }
    }
}
