using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueLogicalAccountWaitSqlTests
{
    [Fact]
    public void CompletionCheckpointAcceptsOwnProposalButRejectsDependencyWait()
    {
        var waiting = new CompleteExecutionQueueItemRequest(true, JsonSerializer.Serialize(
            new LogicalAccountAutomationResult(LogicalAccountAutomationResult.WaitingForAccountApplication, "Esperando", ApprovalTaskId: Guid.NewGuid())));
        Assert.Throws<InvalidOperationException>(() => ExecutionQueueCompletionCheckpoint.Create(Guid.NewGuid(),
            ExecutionQueueTypes.ResolveLogicalAccountRequirement, nameof(AccessDeviation), 1, "{}", waiting));
        var ownProposal = waiting with { ResultJson = JsonSerializer.Serialize(new LogicalAccountAutomationResult(
            "AwaitingAccountApplication", "Propuesta registrada", ApprovalTaskId: Guid.NewGuid())) };
        var checkpoint = ExecutionQueueCompletionCheckpoint.Create(Guid.NewGuid(), ExecutionQueueTypes.ResolveLogicalAccountRequirement,
            nameof(AccessDeviation), 1, "{}", ownProposal);
        Assert.NotNull(ExecutionQueueCompletionCheckpoint.Read(checkpoint.Write("{}"), checkpoint.QueueId,
            checkpoint.JobType, checkpoint.EntityType, checkpoint.EntityId, "{}"));
        Assert.False(LogicalAccountAutomationResult.IsDependencyWait(ExecutionQueueSystemJobTypes.QueueSmokeTest, waiting.ResultJson));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DependencyWaitPreservesBudgetAndRespectsControlWithExactAttempt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        foreach (var control in new[] { "Esperar", "Pausar", "Cancelar" })
        {
            await using var db = fixture.CreateContext();
            var person = new Person { EmployeeNumber = control, FirstName = "Persona", LastName = control };
            db.Add(person); await db.SaveChangesAsync();
            var incident = new AccessDeviation { DeviationNumber = control, PersonId = person.Id };
            var dependency = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Paused,
                PayloadJson = "{\"operationVariant\":\"AccountCreationPlan\"}" };
            db.AddRange(incident, dependency); await db.SaveChangesAsync();
            var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
                EntityType = nameof(AccessDeviation), EntityId = incident.Id, OperationVersion = FormalLogicalAccountCause.Version,
                QueueName = ExecutionQueueNames.IamAccess, Status = ExecutionQueueStatuses.Running,
                Attempts = 1, MaxAttempts = 3, LockedByWorkerName = "worker-espera", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
            db.Add(job); await db.SaveChangesAsync();
            var handler = new WaitHandler(dependency.PublicId);
            var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
            var queue = new ExecutionQueueService(db);
            var claimed = (await queue.GetByInternalIdAsync(job.Id))!;
            var outcome = await dispatcher.ProcessAsync(claimed, new AllowRuntime(), default);
            Assert.True(outcome.Success); Assert.Equal(1, handler.Calls);
            // El control llega después del handler, antes del cierre, desde otro contexto.
            await using (var controlDb = fixture.CreateContext())
                await controlDb.ExecutionQueueItems.Where(x => x.Id == job.Id).ExecuteUpdateAsync(set => set
                    .SetProperty(x => x.PauseRequested, control == "Pausar")
                    .SetProperty(x => x.CancelRequested, control == "Cancelar"));
            await using (var completionDb = fixture.CreateContext())
                await new ExecutionQueueService(completionDb).CompleteOwnedByInternalIdAsync(job.Id, "worker-espera",
                    outcome with { ExpectedAttempt = claimed.Attempts });
            await db.Entry(job).ReloadAsync();
            Assert.Equal(control == "Pausar" ? ExecutionQueueStatuses.Paused : control == "Cancelar"
                ? ExecutionQueueStatuses.Cancelled : ExecutionQueueStatuses.Queued, job.Status);
            Assert.False(ExecutionQueueCompletionCheckpoint.Contains(job.ResultJson));
            Assert.Equal(1, job.Attempts); Assert.Equal(3, job.MaxAttempts);
            Assert.Equal(AccessDeviationStatuses.Open, incident.Status);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LegacyWaitCheckpointCannotReplayOrBecomeSuccessfulCompletion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        foreach (var throughClaim in new[] { false, true })
        {
            await using var db = fixture.CreateContext();
            var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
                EntityType = nameof(AccessDeviation), EntityId = null, QueueName = ExecutionQueueNames.IamAccess,
                Status = ExecutionQueueStatuses.Running, Attempts = 59023, MaxAttempts = 59024,
                LockedByWorkerName = "worker-anterior", LockedUntil = DateTimeOffset.UtcNow.AddHours(-1),
                LastHeartbeatAt = DateTimeOffset.UtcNow.AddHours(-1), StartedAt = DateTimeOffset.UtcNow.AddHours(-1) };
            job.ResultJson = LegacyWaitCheckpoint(job, Guid.NewGuid());
            db.Add(job); await db.SaveChangesAsync();
            Assert.Null(ExecutionQueueCompletionCheckpoint.Read(job.ResultJson, job.PublicId, job.JobType, job.EntityType, job.EntityId, job.PayloadJson));
            Assert.NotNull(ExecutionQueueCompletionCheckpoint.ReadDependencyWait(job.ResultJson, job.PublicId, job.JobType, job.EntityType, job.EntityId, job.PayloadJson));
            Assert.Null(ExecutionQueueCompletionCheckpoint.ReadDependencyWait(job.ResultJson, job.PublicId, job.JobType, job.EntityType, job.EntityId, "{\"otro\":true}"));
            var handler = new WaitHandler(Guid.NewGuid());
            var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
            var queue = new ExecutionQueueService(db);
            var outcome = await dispatcher.ProcessAsync((await queue.GetByInternalIdAsync(job.Id))!, new AllowRuntime(), default);
            Assert.False(outcome.Success); Assert.False(outcome.Retryable); Assert.Equal(0, handler.Calls);
            if (throughClaim) Assert.Null(await queue.ClaimNextAsync("otro-worker", TimeSpan.FromMinutes(10)));
            else Assert.Equal(1, await queue.RecoverStaleRunningItemsAsync());
            await db.Entry(job).ReloadAsync();
            Assert.Equal(ExecutionQueueStatuses.Failed, job.Status);
            Assert.Equal(59023, job.Attempts); Assert.Equal(59024, job.MaxAttempts);
            Assert.True(ExecutionQueueCompletionCheckpoint.Contains(job.ResultJson));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ClaimRecoveryKeepsPauseInsteadOfSchedulingAnotherAttempt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var job = new ExecutionQueueItem { JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest,
            Status = ExecutionQueueStatuses.Running, QueueName = ExecutionQueueNames.IamAccess,
            PauseRequested = true, Attempts = 1, MaxAttempts = 3, LockedByWorkerName = "worker-anterior",
            LockedUntil = DateTimeOffset.UtcNow.AddHours(-1), LastHeartbeatAt = DateTimeOffset.UtcNow.AddHours(-1),
            StartedAt = DateTimeOffset.UtcNow.AddHours(-1) };
        db.Add(job); await db.SaveChangesAsync();
        Assert.Null(await new ExecutionQueueService(db).ClaimNextAsync("worker-nuevo", TimeSpan.FromMinutes(10)));
        await db.Entry(job).ReloadAsync();
        Assert.Equal(ExecutionQueueStatuses.Paused, job.Status); Assert.True(job.PauseRequested);
        Assert.Equal(1, job.Attempts); Assert.Equal(3, job.MaxAttempts);
    }

    private static string LegacyWaitCheckpoint(ExecutionQueueItem job, Guid dependency)
    {
        // Construir el formato anterior deliberadamente: Create ya impide grabarlo.
        var result = new CompleteExecutionQueueItemRequest(true, JsonSerializer.Serialize(new LogicalAccountAutomationResult(
            LogicalAccountAutomationResult.WaitingForAccountApplication, "Espera histórica", ApprovalTaskId: dependency)));
        return new ExecutionQueueCompletionCheckpoint(job.PublicId, job.JobType, job.EntityType, job.EntityId,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(job.PayloadJson))), result).Write(result.ResultJson);
    }

    private sealed class WaitHandler(Guid dependency) : IExecutionQueueJobHandler
    {
        public int Calls { get; private set; }
        public bool IsFallback => false;
        public bool CanHandle(string jobType) => jobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement;
        public Task<object> HandleAsync(ExecutionQueueJobContext context, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<object>(new LogicalAccountAutomationResult(LogicalAccountAutomationResult.WaitingForAccountApplication,
                "Esperando otra Cuenta", ApprovalTaskId: dependency));
        }
    }

    private sealed class AllowRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken ct) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken ct, string? checkpointToken = null)
            => Task.CompletedTask;
    }
}
