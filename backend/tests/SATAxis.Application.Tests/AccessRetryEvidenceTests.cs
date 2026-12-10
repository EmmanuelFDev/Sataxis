using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccessRetryEvidenceTests
{
    [Theory]
    [InlineData(true, false, true, true, true)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(false, false, false, true, true)]
    [InlineData(false, false, false, false, false)]
    public void AutomaticRetryRequiresTransientFailureAndProvenAbsenceOfOutstandingEffects(
        bool started, bool possible, bool rollback, bool transient, bool expected)
    {
        var evidence = new AccessRetryEvidence(1, transient, started, possible, rollback);
        var json = JsonSerializer.Serialize(new { externalMutationStarted = started, retryEvidence = evidence });
        Assert.Equal(expected, AccessRemediationExecutionPolicy.CanRetryAutomatically(AccessRemediationStatuses.Failed, json));
        Assert.Equal(!evidence.CanRepeatWithoutExternalResolution, AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(4, json));
        Assert.Equal(evidence.CanRepeatWithoutExternalResolution, AccessRemediationExecutionPolicy.GetRetryBlockReason(
            ExecutionQueueTypes.AccessRemediationExecution, ExecutionQueueStatuses.Failed, 4, "", json) is null);
        Assert.Equal(evidence.CanRepeatWithoutExternalResolution, AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(
            AccessRemediationStatuses.Failed, json, false) is null);
        Assert.Equal(started, AccessRemediationExecutionPolicy.HasPossibleExternalMutation(4, json));
    }

    [Theory]
    [InlineData("{\"externalMutationStarted\":true,\"retryEvidence\":{}}")]
    [InlineData("{\"externalMutationStarted\":false,\"retryEvidence\":{\"version\":1,\"transientFailure\":true}}")]
    [InlineData("{\"externalMutationStarted\":false,\"retryEvidence\":true}")]
    [InlineData("{\"externalMutationStarted\":false,\"retryEvidence\":{\"version\":2,\"transientFailure\":true,\"externalMutationStarted\":false,\"externalEffectPossible\":false,\"transactionRolledBack\":null}}")]
    [InlineData("{\"externalMutationStarted\":true,\"retryEvidence\":{\"version\":1,\"transientFailure\":true,\"externalMutationStarted\":false,\"externalEffectPossible\":false,\"transactionRolledBack\":null}}")]
    public void IncompleteUnknownOrContradictoryEvidenceNeverAuthorizesRetry(string json)
    {
        Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically(AccessRemediationStatuses.Failed, json));
        Assert.True(AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(4, json));
    }

    [Theory]
    [InlineData(false, true, true, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, true, true)]
    public void RollbackDoesNotEraseHistoryOrResolveAnEarlierEffect(bool earlierEffect, bool rollback, bool coversOperation, bool remains)
    {
        var payload = new Dictionary<string, string>
        {
            ["externalMutationStarted"] = "true", ["externalMutationSequence"] = "1"
        };
        var result = AccessImpactService.TrackAttemptEffects(payload, 0, earlierEffect,
            AccessImpactService.PlatformExecutionResult.Failed("Fallo SQL") with
            { Retryable = true, TransactionRolledBack = rollback, RollbackCoversOperation = coversOperation });
        Assert.Equal("true", payload["externalMutationStarted"]);
        Assert.True(result.ExternalMutationPossible);
        Assert.Equal(remains, AccessImpactService.HasOutstandingExternalEffects(payload));
        Assert.Equal(!remains, AccessImpactService.BuildRetryEvidence(result, payload).CanRepeatWithoutExternalResolution);
    }

    [Fact]
    public void AggregationCannotForgetASuccessfulMutationBeforeAFailedRolledBackOperation()
    {
        AccessImpactOperationDto Operation(bool verified, AccessRetryEvidence evidence) => new("Grant", null, "", "", null,
            "", null, "", "SqlServer", false, true, verified, false, verified ? "Executed" : "Failed", "", "", null, "")
            { RetryEvidence = evidence };
        var committed = Operation(true, new(1, false, true, true, null));
        var rolledBack = Operation(false, new(1, true, true, false, true));
        var together = AccessRetryEvidence.Combine([committed, rolledBack]);
        Assert.NotNull(together);
        Assert.True(together.ExternalEffectPossible);
        Assert.False(together.CanRepeatWithoutExternalResolution);
        Assert.True(AccessRetryEvidence.Combine([rolledBack])!.CanRepeatWithoutExternalResolution);
    }

    [Fact]
    public async Task ConnectionFailureDefersToWorkerWithoutConsumingAllInternalRetries()
    {
        var calls = 0;
        var evidence = new List<AccessImpactService.PlatformExecutionResult>();
        var result = await AccessImpactService.ExecuteWithRetryAsync(_ =>
        {
            calls++;
            return Task.FromResult(AccessImpactService.PlatformExecutionResult.Failed("Destino inaccesible") with
                { Retryable = true, DeferRetryToWorker = true });
        }, 10, TechnicalPermissionIdempotencyModes.Executor, true, false, CancellationToken.None,
            (attempt, _) => { evidence.Add(attempt); return Task.CompletedTask; });
        Assert.Equal(1, calls);
        Assert.Single(evidence);
        Assert.False(result.Verified);
        Assert.True(result.Retryable);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void IdempotenceAllowsReplayWithoutPretendingAnUnknownEffectWasRolledBack(bool idempotent, bool expected)
    {
        var evidence = new AccessRetryEvidence(1, true, true, true, null) { IdempotentReplaySafe = idempotent };
        var json = JsonSerializer.Serialize(new { externalMutationStarted = true, retryEvidence = evidence });
        Assert.Equal(expected, AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", json));
        Assert.Equal(expected, AccessRemediationExecutionPolicy.GetRetryBlockReason(
            ExecutionQueueTypes.AccessRemediationExecution, "Failed", 3, "", json) is null);
        Assert.Equal(expected, AccessRemediationExecutionPolicy.GetTaskRetryBlockReason("Failed", json, false) is null);
        Assert.True(AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(3, json));
        Assert.NotNull(AccessRemediationExecutionPolicy.GetCancelBlockReason(
            ExecutionQueueTypes.AccessRemediationExecution, "Failed", 3, json));
    }

    [Theory]
    [InlineData("Grant", true, 1, 0)]
    [InlineData("Grant", false, 0, 0)]
    [InlineData("Revoke", true, 1, 0)]
    [InlineData("Rollback", true, 1, 0)]
    [InlineData("Rollback", false, 0, 0)]
    public async Task DeclaredIdempotentScriptCanReplayWithoutRequiringAQuery(string operation, bool idempotent, int writes, int reads)
    {
        var actualWrites = 0;
        var actualReads = 0;
        var result = await AccessImpactService.ExecuteAfterUncertainAttemptAsync(operation, false,
            _ => { actualReads++; return Task.FromResult(AccessImpactService.PlatformExecutionResult.Success("Consulta")); },
            _ => { actualWrites++; return Task.FromResult(AccessImpactService.PlatformExecutionResult.Success("Asignado")); },
            CancellationToken.None, idempotent);
        Assert.Equal(writes, actualWrites);
        Assert.Equal(reads, actualReads);
        Assert.Equal(idempotent, result.Verified);
    }

    [Fact]
    public void ACompensationWithoutReplayGuaranteeRevokesTheWholeOperationGuarantee()
    {
        var payload = new Dictionary<string, string>
        {
            ["externalMutationStarted"] = "true", ["externalMutationSequence"] = "1",
            ["sataxisIdempotentReplaySafe"] = "true"
        };
        var failure = AccessImpactService.TrackAttemptEffects(payload, 0, false,
            AccessImpactService.PlatformExecutionResult.Failed("Sin respuesta") with { Retryable = true, IdempotentReplaySafe = true });
        Assert.True(AccessImpactService.BuildRetryEvidence(failure, payload).CanReplaySafely);
        payload["externalMutationSequence"] = "2";
        var rollback = AccessImpactService.TrackAttemptEffects(payload, 1, true,
            AccessImpactService.PlatformExecutionResult.Failed("Compensación incierta"));
        Assert.False(AccessImpactService.BuildRetryEvidence(rollback, payload).CanReplaySafely);
    }

    [Theory]
    [InlineData(1, "", false, true)]
    [InlineData(0, "{\"status\":\"Failed\"}", false, true)]
    [InlineData(0, "{\"status\":\"Failed\",\"retryable\":false}", false, false)]
    [InlineData(1, "{\"status\":\"Failed\",\"retryable\":false}", false, false)]
    [InlineData(0, "not-json", false, false)]
    [InlineData(0, "", true, true)]
    public void ScriptFailureClassificationDoesNotDiscardTheDeclaredRetryContract(int exitCode, string output, bool timedOut, bool retryable)
    {
        var result = AccessImpactService.ToPlatformExecutionResult("PowerShell",
            new(exitCode, output, "", timedOut), new Dictionary<string, string>(), false);
        Assert.False(result.Verified);
        Assert.Equal(retryable, result.Retryable);
        Assert.Equal(timedOut, result.DeferRetryToWorker);
    }

    [Theory]
    [InlineData("PowerShell", "Executor", "Grant", true)]
    [InlineData("PowerShell", "None", "Grant", false)]
    [InlineData("CommandLine", "Executor", "Revoke", true)]
    [InlineData("SqlServer", "Executor", "Grant", true)]
    [InlineData("PowerShell", "Executor", "Rollback", true)]
    [InlineData("ActiveDirectoryLdap", "None", "Grant", true)]
    [InlineData("ActiveDirectoryLdap", "Executor", "Rollback", false)]
    [InlineData("Sap", "Executor", "Grant", false)]
    public void NativeAndExplicitScriptGuaranteesApplyOnlyToTheOriginalAuthorizedOperation(string type, string mode, string operation, bool expected)
    {
        var connector = new Connector();
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!.SetValue(connector, new TechnicalConnection { Type = type });
        var command = AccessImpactService.BuildRuntimeCommand(new TechnicalPermission { Code = "P" },
            [new TechnicalPermissionOperation { OperationType = operation, CommandTemplate = "comando", IdempotencyMode = mode }], operation);
        var payload = new Dictionary<string, string> { ["sataxisOriginalMutationOperation"] = operation };
        Assert.Equal(expected, AccessImpactService.HasReplaySafety(connector, null, null, command, operation, payload));
        payload["sataxisOriginalMutationOperation"] = "Otra operación";
        Assert.False(AccessImpactService.HasReplaySafety(connector, null, null, command, operation, payload));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANewWorkerAttemptPreservesEarlierMutationHistoryAndItsRemainingEffects(bool rolledBack)
    {
        var previous = new AccessRetryEvidence(1, true, true, !rolledBack, rolledBack ? true : null) { IdempotentReplaySafe = true };
        var payload = new Dictionary<string, string>
        { ["externalMutationStarted"] = "false", ["externalMutationSequence"] = "0", ["sataxisIdempotentReplaySafe"] = "true" };
        AccessImpactService.RestoreRetryHistory(payload, JsonSerializer.Serialize(new { externalMutationStarted = true, retryEvidence = previous }));
        var queryFailed = AccessImpactService.PlatformExecutionResult.Failed("Consulta sin conexión") with { Retryable = true };
        var current = AccessImpactService.TrackAttemptEffects(payload, 0, !rolledBack, queryFailed);
        var facts = AccessImpactService.BuildRetryEvidence(current, payload);
        Assert.True(facts.ExternalMutationStarted);
        Assert.Equal(!rolledBack, facts.ExternalEffectPossible);
        Assert.True(facts.CanReplaySafely);
        Assert.False(current.ExternalMutationPossible); // La consulta actual no envió otra escritura.
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SqlCancellationWrappersPreserveTheClosestRollbackDecision(bool rollback)
    {
        var provider = new InvalidOperationException("Error SQL");
        provider.Data["SATAxis.ExternalTransactionRolledBack"] = true;
        var cancellation = new OperationCanceledException("Se canceló la operación SQL", provider);
        Assert.True(AccessImpactService.ReadTransactionRollback(cancellation, null));
        cancellation.Data["SATAxis.ExternalTransactionRolledBack"] = rollback;
        Assert.Equal(rollback, AccessImpactService.ReadTransactionRollback(cancellation, null));
    }
}
