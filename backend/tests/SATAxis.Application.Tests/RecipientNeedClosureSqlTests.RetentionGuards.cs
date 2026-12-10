using System.Data.Common;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Theory]
    [InlineData("CurrentNeed")]
    [InlineData("FutureNeed")]
    [InlineData("PendingTask")]
    [InlineData("FailedTask")]
    [InlineData("Present")]
    [InlineData("Identity")]
    [InlineData("Resource")]
    [InlineData("Evidence")]
    public async Task RetentionGuardsApplyToReviewAccessCompletionAndReleasedResources(string blocker)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var completed = await CompletionJobAsync(db, seed.TaskId);
        completed.Status = ExecutionQueueStatuses.Completed; completed.FinishedAt = DateTimeOffset.UtcNow;
        switch (blocker)
        {
            case "CurrentNeed": await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddDays(-1)); break;
            case "FutureNeed": await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddDays(5)); break;
            case "PendingTask": (await db.AccessRemediationTasks.SingleAsync()).Status = AccessRemediationStatuses.PendingApproval; break;
            case "FailedTask": (await db.AccessRemediationTasks.SingleAsync()).Status = AccessRemediationStatuses.Failed; break;
            case "Present": (await db.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState = TechnicalAccessAssignmentStates.Present; break;
            case "Identity": (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountId = "identidad-nueva"; break;
            case "Resource": (await db.TechnicalAccessResources.SingleAsync()).ExternalReference = "destino-nuevo"; break;
            case "Evidence": db.Remove(await db.PlatformAccessChangeEvidence.SingleAsync()); break;
        }
        await db.SaveChangesAsync();
        async Task AssertKeptAsync() => Assert.False(await db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId); await AssertKeptAsync();
        await Service(db).ReevaluateUnusedRecipientsByInternalIdAsync(completed.Id); await AssertKeptAsync();
        var (_, execution) = await StartRetentionReviewAsync(db, seed);
        var result = await Service(db).ReviewUnusedRecipientsPageAsync(execution);
        Assert.Equal(0, result.Retired); await AssertKeptAsync();
        Assert.Single(await db.Accounts.ToArrayAsync()); Assert.Single(await db.AccountTechnicalConnections.ToArrayAsync());
    }

    [Theory]
    [InlineData(false, "Queued", 0)]
    [InlineData(true, "Queued", 0)]
    [InlineData(false, "Retry", 0)]
    [InlineData(true, "Retry", 0)]
    [InlineData(false, "Running", 1)]
    [InlineData(true, "Running", 1)]
    [InlineData(false, "BeforeTarget", 3)]
    [InlineData(true, "BeforeTarget", 3)]
    [InlineData(false, "BetweenTargets", 4)]
    [InlineData(true, "BetweenTargets", 4)]
    public async Task RetentionKeepStopsQueuedRunningAndRetriedQueriesAndPreservesCompletedEvidence(bool role, string phase, int policyRead)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        await setup.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var seed = await SeedAsync(setup, role, nativeSql: true);
        var mechanism = role ? (await setup.TechnicalRoles.SingleAsync()).AccessMechanismId : (await setup.TechnicalPermissions.SingleAsync()).AccessMechanismId;
        await AddUnobservedSqlTargetAsync(setup, seed, role, mechanism);
        await AddUnobservedSqlTargetAsync(setup, seed, role, mechanism);
        var (rootId, review) = await StartRetentionReviewAsync(setup, seed);
        var reviewed = await Service(setup).ReviewUnusedRecipientsPageAsync(review);
        Assert.Equal(1, reviewed.PendingVerification);
        await new ExecutionQueueService(setup).CompleteOwnedByInternalIdAsync(rootId, review.LockedByWorkerName!, new(true, reviewed.CheckpointJson));
        var task = await setup.AccessRemediationTasks.SingleAsync(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification);
        var job = await setup.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id);
        var originalEvidence = await setup.PlatformAccessChangeEvidence.Select(x => x.Id).ToArrayAsync();
        if (phase == "Retry")
        {
            var user = new SysUser { Username = "reintento-retencion", IsActive = true };
            var admin = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración de prueba" };
            setup.AddRange(user, admin); await setup.SaveChangesAsync();
            setup.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = admin.Id });
            job.Status = ExecutionQueueStatuses.Failed; job.Attempts = 1; job.FinishedAt = DateTimeOffset.UtcNow;
            var history = JsonNode.Parse(job.ResultJson)!.AsObject(); history["errorCode"] = "SQL_TRANSIENT_1205"; history["retryable"] = true;
            job.ResultJson = history.ToJsonString(); job.ErrorMessage = "Fallo previo a la consulta";
            task.Status = AccessRemediationStatuses.Failed; task.ResultSummary = "{\"errorCode\":\"SQL_TRANSIENT_1205\",\"retryable\":true}";
            await setup.SaveChangesAsync();
            await new ExecutionQueueService(setup, new ClosureRetryActor(user.PublicId), PartialUpdateSqlFixture.Audit(setup), () => Service(setup)).RetryByInternalIdAsync(job.Id);
            setup.ChangeTracker.Clear(); job = await setup.ExecutionQueueItems.SingleAsync(x => x.Id == job.Id);
        }
        async Task KeepAsync()
        {
            await using var editor = fixture.CreateContext();
            editor.SystemParameters.Add(new() { Key = AccountRecipientRetentionPolicy.ParameterKey, Value = "Keep" });
            await editor.SaveChangesAsync();
        }
        if (policyRead == 0) await KeepAsync();
        job.Status = ExecutionQueueStatuses.Running; job.Attempts++;
        job.LockedByWorkerName = "worker-consulta-retencion"; job.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
        await setup.SaveChangesAsync();
        var gate = new RetentionPolicyReadGate(policyRead);
        await using var executing = RetentionContext(fixture, gate);
        var executor = new AccessImpactService(executing, PartialUpdateSqlFixture.Audit(executing), new EffectiveAccessCalculationService(executing), null!, Service(executing));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var running = executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
            new(IsDryRun: false, InternalExecutionQueueItemId: job.Id, ExecutionQueueWorkerName: job.LockedByWorkerName), deadline.Token);
        try
        {
            if (policyRead > 0) { await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); await KeepAsync(); gate.Release.TrySetResult(); }
            var result = Assert.IsType<AutomatedRemediationResultDto>(await running);
            Assert.Equal(AccessRemediationStatuses.Cancelled, result.Status);
            await ClosureQueue(executing).CompleteOwnedByInternalIdAsync(job.Id, job.LockedByWorkerName,
                new(true, result.ResultJson) { ExpectedAttempt = job.Attempts });
        }
        finally { gate.Release.TrySetResult(); deadline.Cancel(); }
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        var proofs = await verify.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == task.Id).ToArrayAsync();
        Assert.Equal(phase == "BetweenTargets" ? 1 : 0, proofs.Length);
        Assert.All(proofs, proof => Assert.Equal("Query", proof.Operation));
        Assert.Equal(originalEvidence.Length, await verify.PlatformAccessChangeEvidence.CountAsync(x => originalEvidence.Contains(x.Id)));
        var final = (await RecipientRetentionReviewQuery.ReadAsync(verify, review.PublicId, 1, 10, default))!;
        Assert.True(final.IsFinal); Assert.Equal(0, final.Retired); Assert.Equal(1, final.Retained);
    }

    private sealed class RetentionPolicyReadGate(int stopAt) : DbCommandInterceptor
    {
        private int _reads;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (stopAt > 0 && command.CommandText.Contains("AccountRecipientRetention.Mode", StringComparison.Ordinal)
                && Interlocked.Increment(ref _reads) == stopAt)
            { Entered.TrySetResult(); await Release.Task.WaitAsync(cancellationToken); }
            return result;
        }
    }
}
