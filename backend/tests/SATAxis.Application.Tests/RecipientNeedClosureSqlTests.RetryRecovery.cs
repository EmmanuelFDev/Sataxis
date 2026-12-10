using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task HistoricalClosureQueryCanRetryFromTheJobOrItsRootWithoutReplayingAWrite(bool role, bool throughRoot)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (seed, query, job, root, actor) = await PrepareClosureRetryAsync(db, role);
        const string historical = "{\"errorCode\":\"SQL_TRANSIENT_1205\",\"retryable\":true,\"message\":\"Interbloqueo durante el guardado inicial.\"}";
        var oldResult = JsonNode.Parse(historical)!.AsObject();
        var checkpoint = JsonNode.Parse(job.ResultJson)!.AsObject();
        foreach (var property in checkpoint) oldResult[property.Key] = property.Value?.DeepClone();
        job.Status = ExecutionQueueStatuses.Failed;
        job.Attempts = 1;
        job.FinishedAt = DateTimeOffset.UtcNow;
        job.ResultJson = oldResult.ToJsonString();
        job.ErrorMessage = "Interbloqueo durante el guardado inicial.";
        query.Status = AccessRemediationStatuses.Failed;
        query.ResultSummary = historical;
        query.ErrorMessage = job.ErrorMessage;
        var log = new ExecutionQueueItemLog { ExecutionQueueItemId = job.Id, Level = "Error",
            Message = job.ErrorMessage, DetailsJson = job.ResultJson };
        db.Add(log);
        await db.SaveChangesAsync();
        var original = job.ResultJson;
        var scope = checkpoint["policyAccessReconciliationCheckpoint"]!.ToJsonString();
        var queue = new ExecutionQueueService(db, actor, PartialUpdateSqlFixture.Audit(db), () => Service(db));
        var row = Assert.IsType<ExecutionQueueItemDto>(await queue.GetByInternalIdAsync(job.Id));
        Assert.Null(row.RetryBlockReason);
        Assert.True(row.ActionCapabilities!.CanRetry.Allowed);
        var plan = Assert.IsType<ExecutionQueueRetryPlanDto>(await queue.GetDescendantRetryPlanAsync(root.PublicId));
        Assert.Equal(job.PublicId, Assert.Single(plan.Targets).Id);
        Assert.Equal(original, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == job.Id)).ResultJson);
        if (throughRoot)
        {
            var retried = await queue.RetryDescendantsAsync(root.PublicId,
                new(plan.RootRowVersion, plan.Targets, "Repetir la consulta de cierre que falló antes del Conector."));
            Assert.Equal(1, retried!.Accepted);
        }
        else await queue.RetryByInternalIdAsync(job.Id);
        db.ChangeTracker.Clear();
        var ready = await db.ExecutionQueueItems.SingleAsync(x => x.Id == job.Id);
        Assert.Equal(1, ready.Attempts);
        Assert.Equal(2, ready.MaxAttempts);
        Assert.Equal(scope, JsonNode.Parse(ready.ResultJson)!["policyAccessReconciliationCheckpoint"]!.ToJsonString());
        Assert.Equal(historical, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == query.Id)).ResultSummary);
        ready.Status = ExecutionQueueStatuses.Running;
        ready.Attempts++;
        ready.LockedByWorkerName = "worker-recuperacion-cierre";
        ready.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
        await db.SaveChangesAsync();
        var executor = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db),
            new EffectiveAccessCalculationService(db), null!, Service(db));
        var result = Assert.IsType<AutomatedRemediationResultDto>(await executor.ExecuteAccessRemediationTaskByInternalIdAsync(query.Id,
            new(IsDryRun: false, InternalExecutionQueueItemId: ready.Id, ExecutionQueueWorkerName: ready.LockedByWorkerName)));
        Assert.Equal(AccessRemediationStatuses.Verified, result.Status);
        await queue.CompleteOwnedByInternalIdAsync(ready.Id, ready.LockedByWorkerName,
            new(true, result.ResultJson) { ExpectedAttempt = 2 });
        db.ChangeTracker.Clear();
        Assert.Equal(ExecutionQueueStatuses.Completed,
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == ready.Id)).Status);
        Assert.True((await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.RecipientId)).IsDeleted);
        var proofs = await db.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == query.Id).ToArrayAsync();
        Assert.NotEmpty(proofs);
        Assert.All(proofs, proof => Assert.Equal(TechnicalPermissionOperationTypes.Query, proof.Operation));
        Assert.Equal(original, (await db.ExecutionQueueItemLogs.SingleAsync(x => x.Id == log.Id)).DetailsJson);
    }

    [Theory]
    [InlineData(false, "Running")]
    [InlineData(true, "Running")]
    [InlineData(false, "Owner")]
    [InlineData(true, "Owner")]
    [InlineData(false, "Account")]
    [InlineData(true, "Account")]
    [InlineData(false, "Scope")]
    [InlineData(true, "Scope")]
    [InlineData(false, "Evidence")]
    [InlineData(true, "Evidence")]
    public async Task FailureBeforePlatformKeepsItsPhaseAndAnyPreviousEffect(bool previousEffect, string failAt)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long jobId;
        long taskId;
        await using (var setup = fixture.CreateContext())
        {
            var prepared = await PrepareClosureRetryAsync(setup, false);
            prepared.Query.Status = AccessRemediationStatuses.PendingExecution;
            if (previousEffect) prepared.Query.ResultSummary = "{\"externalMutationStarted\":true}";
            prepared.Job.Status = ExecutionQueueStatuses.Running;
            prepared.Job.Attempts = 1;
            prepared.Job.LockedByWorkerName = "worker-inicio-cierre";
            prepared.Job.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
            await setup.SaveChangesAsync();
            jobId = prepared.Job.Id;
            taskId = prepared.Query.Id;
        }
        var fault = new InitialRunningFailure(failAt);
        await using var configuration = fixture.CreateContext();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .UseSqlServer(configuration.Database.GetConnectionString(), sql => sql.EnableRetryOnFailure(0))
            .AddInterceptors(fault).Options);
        var executor = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db),
            new EffectiveAccessCalculationService(db), null!, Service(db));
        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            executor.ExecuteAccessRemediationTaskByInternalIdAsync(taskId,
                new(IsDryRun: false, InternalExecutionQueueItemId: jobId, ExecutionQueueWorkerName: "worker-inicio-cierre")));
        Assert.True(fault.Injected);
        Assert.Equal(!previousEffect, failure.Retryable);
        using var detail = JsonDocument.Parse(failure.ResultJson);
        Assert.Equal(previousEffect, detail.RootElement.GetProperty("externalMutationStarted").GetBoolean());
        Assert.Equal(!previousEffect, AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(failure.ResultJson));
        Assert.Empty(await db.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == taskId).ToArrayAsync());
        Assert.Empty(await db.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == taskId).ToArrayAsync());
    }

    [Fact]
    public async Task ClosureRetryStillRejectsAnUnknownWriteAnActiveSiblingAndAnAlteredScope()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (_, query, job, root, actor) = await PrepareClosureRetryAsync(db, false);
        query.Status = AccessRemediationStatuses.Failed;
        query.ResultSummary = "{}";
        job.Status = ExecutionQueueStatuses.Failed;
        job.Attempts = 1;
        job.FinishedAt = DateTimeOffset.UtcNow;
        job.OperationType = ExecutionOperationTypes.Query;
        query.RemediationType = "GovernedPermissionRevoke";
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, actor);
        var row = Assert.IsType<ExecutionQueueItemDto>(await queue.GetByInternalIdAsync(job.Id));
        Assert.False(row.ActionCapabilities!.CanRetry.Allowed);
        Assert.Empty((await queue.GetDescendantRetryPlanAsync(root.PublicId))!.Targets);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(job.Id));

        query = await db.AccessRemediationTasks.SingleAsync(x => x.Id == query.Id);
        query.RemediationType = AccessRemediationTypes.RecipientClosureVerification;
        var sibling = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = query.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Queued };
        db.Add(sibling);
        await db.SaveChangesAsync();
        row = Assert.IsType<ExecutionQueueItemDto>(await queue.GetByInternalIdAsync(job.Id));
        Assert.False(row.ActionCapabilities!.CanRetry.Allowed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(job.Id));

        // La consulta pierde su autorización causal si desaparece su checkpoint exacto.
        db.ChangeTracker.Clear();
        sibling = await db.ExecutionQueueItems.SingleAsync(x => x.Id == sibling.Id);
        db.Remove(sibling);
        job = await db.ExecutionQueueItems.SingleAsync(x => x.Id == job.Id);
        job.ResultJson = "{}";
        await db.SaveChangesAsync();
        await queue.RetryByInternalIdAsync(job.Id);
        job = await db.ExecutionQueueItems.SingleAsync(x => x.Id == job.Id);
        job.Status = ExecutionQueueStatuses.Running;
        job.Attempts++;
        job.LockedByWorkerName = "worker-alcance-cierre";
        job.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
        await db.SaveChangesAsync();
        var executor = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db),
            new EffectiveAccessCalculationService(db), null!, Service(db));
        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            executor.ExecuteAccessRemediationTaskByInternalIdAsync(query.Id,
                new(IsDryRun: false, InternalExecutionQueueItemId: job.Id, ExecutionQueueWorkerName: job.LockedByWorkerName)));
        Assert.False(failure.Retryable);
        Assert.Contains("alcance", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await db.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == query.Id).ToArrayAsync());
    }

    private static async Task<(Seed Seed, AccessRemediationTask Query, ExecutionQueueItem Job,
        ExecutionQueueItem Root, ICurrentSysUserService Actor)> PrepareClosureRetryAsync(SataxisDbContext db, bool role)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var seed = await SeedAsync(db, role, nativeSql: true);
        var mechanism = role ? (await db.TechnicalRoles.SingleAsync()).AccessMechanismId
            : (await db.TechnicalPermissions.SingleAsync()).AccessMechanismId;
        await AddUnobservedSqlTargetAsync(db, seed, role, mechanism);
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        var query = await db.AccessRemediationTasks.SingleAsync(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification);
        var job = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == query.Id);
        var root = new ExecutionQueueItem { EntityType = "AgileGuild", EntityId = 1, EntitySequence = 1,
            JobType = ExecutionQueueTypes.AgileStructureModelApplication, Status = ExecutionQueueStatuses.Completed,
            FinishedAt = DateTimeOffset.UtcNow, OperationType = ExecutionOperationTypes.Deactivate };
        var user = new SysUser { Username = "recuperacion-cierre", IsActive = true };
        var admin = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración de prueba" };
        db.AddRange(root, user, admin);
        await db.SaveChangesAsync();
        job.ParentExecutionQueueItemId = root.Id;
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = admin.Id });
        await db.SaveChangesAsync();
        return (seed, query, job, root, new ClosureRetryActor(user.PublicId));
    }

    private sealed class InitialRunningFailure(string phase) : DbCommandInterceptor
    {
        internal bool Injected { get; private set; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            var sql = command.CommandText;
            var matches = phase switch
            {
                "Running" => sql.Contains("UPDATE [sataxis].[AccessRemediationTask]", StringComparison.Ordinal)
                    && command.Parameters.Cast<DbParameter>().Any(parameter => Equals(parameter.Value, AccessRemediationStatuses.Running)),
                "Owner" => sql.Contains("FROM [sataxis].[ExecutionQueueItem]", StringComparison.Ordinal),
                "Account" => sql.Contains("FROM [sataxis].[Account] AS", StringComparison.Ordinal),
                "Scope" => sql.Contains("FROM [sataxis].[AccessRemediationTaskOrigin]", StringComparison.Ordinal),
                "Evidence" => sql.Contains("MAX(", StringComparison.Ordinal) && sql.Contains("PlatformAccessChangeEvidence", StringComparison.Ordinal),
                _ => throw new InvalidOperationException("Fase de fallo desconocida en la prueba.")
            };
            if (matches)
            {
                Injected = true;
                throw new TimeoutException("Tiempo de espera agotado antes de la plataforma en la fase " + phase);
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ClosureRetryActor(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public string Username => "recuperacion-cierre";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "recuperacion-cierre";
        public string RequestPath => "/api/executionqueue";
        public string HttpMethod => "POST";
    }
}
