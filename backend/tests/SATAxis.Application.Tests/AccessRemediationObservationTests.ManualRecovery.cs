using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationObservationTests
{
    [Theory]
    [InlineData("ManualFailureRecovery")]
    [InlineData("ExternalOutcomeRecovery")]
    public void RecoveryObservationKeepsTheConnectorCauseAndStructuredEvidenceWithoutSecrets(string mode)
    {
        var taskId = Guid.NewGuid();
        const string secret = "secreto-ficticio-152";
        var operation = new AccessImpactOperationDto("QueryTechnicalPermission", null, "PERM", "Permiso", 1, "qa", 2,
            "AD_NOVA", "ActiveDirectoryLdap", false, true, false, false, "Failed",
            "No se pudo conectar con el servidor. Código LDAP: 81; password=" + secret,
            "password=" + secret, 3, "ticket password=" + secret, AccessRemediationFailureCodes.ObservationFailed);
        var error = AccessImpactService.RecoveryObservationFailure(taskId, mode, [operation], "Se conserva el bloqueo.");
        var failure = new ExecutionFailureClassifier().Classify(error);
        Assert.Equal("ACCESS_REMEDIATION_OBSERVATION_FAILED", failure.ErrorCode);
        Assert.False(failure.Retryable);
        Assert.Contains("LDAP: 81", failure.Summary);
        Assert.DoesNotContain(secret, failure.Summary);
        Assert.DoesNotContain(secret, failure.ResultJson);
        var result = JsonSerializer.Deserialize<AccessRemediationObservationResult>(failure.ResultJson)!;
        Assert.Equal(taskId, result.AccessRemediationTaskId);
        Assert.Equal(mode, result.Mode);
        Assert.Equal("Failed", result.Status);
        var evidence = Assert.Single(result.Operations);
        Assert.Equal(AccessRemediationFailureCodes.ObservationFailed, evidence.FailureCode);
        Assert.Null(evidence.ObservedAccessPresent);
        Assert.False(evidence.Verified);
    }

    [Theory]
    [InlineData("ManualReview", false, "ManualReview", "Revisión", "Revisar acceso")]
    [InlineData("ManualReviewRequired", false, "ManualReviewRequired", "Revisión", "Revisar acceso")]
    [InlineData("ManualReview", true, "Grant", null, "Otorgar acceso")]
    [InlineData("ManualGrant", false, "Grant", null, "Otorgar acceso")]
    [InlineData("ManualRevoke", true, "Revoke", null, "Revocar acceso")]
    [InlineData("GovernedPermissionRevoke", true, "Revoke", null, "Revocar Permiso Técnico")]
    public async Task PendingReviewDoesNotBecomeAGrantAndPhysicalOperationsKeepTheirMeaning(
        string type, bool physical, string operation, string? action, string label)
    {
        await using var db = await CreateDatabaseAsync(includeOriginalExecution: false);
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.RemediationType = type;
        task.RecommendedAction = "Revisar el hallazgo";
        task.Status = AccessRemediationStatuses.Created;
        if (!physical) task.TechnicalPermissionId = null;
        await db.SaveChangesAsync();
        var summaries = await IndependentAccessOperationSummaryQuery.LoadAsync(db, nameof(AccessRemediationTask),
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [task.Id] = [] }, default);
        var summary = Assert.Single(summaries[task.Id]);
        Assert.Equal(task.PublicId, summary.TaskId);
        Assert.Equal(operation, summary.OperationType);
        Assert.Equal(action, summary.ActionLabel);
        Assert.Equal(label, summary.OperationLabel);
        Assert.False(summary.Applied);
    }

    [Theory]
    [InlineData("ManualFailureRecovery")]
    [InlineData("ExternalOutcomeRecovery")]
    public async Task CommittedObservationRecoveryPreservesItsResultWithoutRequiringTheReleasedLease(string mode)
    {
        await using var db = await CreateDatabaseAsync();
        var original = await db.ExecutionQueueItems.SingleAsync();
        original.JobType = ExecutionQueueTypes.AccessRemediationObservation;
        original.RequestSource = mode;
        original.Status = ExecutionQueueStatuses.Completed;
        original.ResultJson = "{\"cierre\":\"conservado\"}";
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var repeated = await service.CompleteOwnedByInternalIdAsync(original.Id, "worker-ya-liberado", new(true, "{}"));
        Assert.Equal(original.ResultJson, repeated!.ResultJson);
        var result = new AccessRemediationObservationResult(Guid.NewGuid(), DateTimeOffset.UtcNow, "Verified", "Cierre confirmado", []) { Mode = mode };
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, observation: new ObservationExecutor(result));
        var context = new ExecutionQueueJobContext(repeated with { Status = "Running", LockedByWorkerName = "worker" },
            QueuePayload.Parse("{}"), new PassiveRuntime());
        await handler.HandleAsync(context, default);
        Assert.True(context.AuthoritativeResultCommitted);
        var runtime = new ManualRecoveryRuntime();
        var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(),
            NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var completion = await dispatcher.ProcessAsync(context.Item, runtime, default);
        Assert.True(completion.Success);
        Assert.Equal(1, runtime.ProgressCalls);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    public async Task ManualFailureResolutionRequiresFinishedExecutionAndRejectsWorkerWrites(
        bool finished, bool workerWrite, bool deletedWrite, bool allowed)
    {
        await using var db = await CreateDatabaseAsync(includeOriginalExecution: workerWrite);
        if (deletedWrite)
        {
            // Una baja lógica conserva el intento y debe seguir bloqueando la resolución.
            db.Remove(await db.ExecutionQueueItems.SingleAsync());
            await db.SaveChangesAsync();
            Assert.True((await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        }
        if (!workerWrite) Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());
        var actor = new SysUser { Username = "operador-manual", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.Remediator, Name = "Operador de prueba", IsActive = true };
        db.AddInitialRoleGrants(role);
        db.AddRange(actor, role);
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.IsAutomatic = false;
        task.ExecutedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        task.VerifiedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        task.VerifierSysUserId = actor.Id;
        await db.SaveChangesAsync();
        var service = new AccessRemediationObservationService(db, new ExecutionQueueService(db),
            new NullAuditWriter(), new ManualRecoveryActor(actor));
        var request = new ManualFailureRecoveryRequest(finished, "La ejecución manual terminó sin lograr el cambio.", "ticket-prueba");
        if (!allowed)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueManualFailureRecoveryAsync(task.PublicId, request));
            Assert.Empty(await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.AccessRemediationObservation).ToListAsync());
        }
        else
        {
            var queued = await service.QueueManualFailureRecoveryAsync(task.PublicId, request);
            Assert.Equal("ManualFailureRecovery", queued!.RequestSource);
            Assert.Equal(ExecutionQueueTypes.AccessRemediationObservation, queued.JobType);
            Assert.Contains("ticket-prueba", queued.PayloadJson);
            Assert.Contains(actor.PublicId.ToString(), queued.PayloadJson);
            Assert.Equal("Failed", (await db.AccessRemediationTasks.SingleAsync()).Status);
            Assert.Equal("Error histórico", task.ErrorMessage);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueManualFailureRecoveryAsync(task.PublicId, request));
        }
    }

    private sealed class ManualRecoveryRuntime : IExecutionQueueJobRuntime
    {
        public int ProgressCalls { get; private set; }
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null)
        {
            if (++ProgressCalls > 1) throw new InvalidOperationException("No se puede actualizar progreso después de confirmar el cierre.");
            return Task.CompletedTask;
        }
    }

    private sealed class ManualRecoveryActor(SysUser user) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.Remediator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de resolución manual";
        public string CorrelationId => "qa152-manual-recovery";
        public string RequestPath => "/api/accessremediationtasks";
        public string HttpMethod => "POST";
    }
}
