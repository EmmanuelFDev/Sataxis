using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AutomaticSynchronizationOperabilityTests
{
    [Theory]
    [InlineData(ExecutionQueueStatuses.Completed, true)]
    [InlineData(ExecutionQueueStatuses.Failed, true)]
    [InlineData(ExecutionQueueStatuses.Cancelled, true)]
    [InlineData(ExecutionQueueStatuses.Rejected, true)]
    [InlineData(ExecutionQueueStatuses.Running, false)]
    [InlineData(ExecutionQueueStatuses.Queued, false)]
    [InlineData(ExecutionQueueStatuses.Paused, false)]
    [InlineData(ExecutionQueueStatuses.Retry, false)]
    [InlineData(ExecutionQueueStatuses.Scheduled, false)]
    public void OnlyTerminalWorkCanReleaseTheAdministrativeReservation(string status, bool expected)
    {
        var row = new ExecutionQueueItem { Status = status };
        Assert.Equal(expected, ApplicationConnectorAccountRecipientAccessService.HasTerminalSynchronizationLease(row));
        row.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
        Assert.False(ApplicationConnectorAccountRecipientAccessService.HasTerminalSynchronizationLease(row));
        row.LockedUntil = null; row.LockedByWorkerName = "ejecutor-anterior";
        Assert.False(ApplicationConnectorAccountRecipientAccessService.HasTerminalSynchronizationLease(row));
    }

    [Theory]
    [InlineData(0, "{}", true)]
    [InlineData(1, "{}", false)]
    [InlineData(1, "{\"externalMutationStarted\":false}", true)]
    [InlineData(1, "{\"externalMutationStarted\":true}", false)]
    [InlineData(0, "{\"externalMutationStarted\":true}", false)]
    [InlineData(2, "{\"externalMutationStarted\":false,\"resultJson\":\"{\\\"externalMutationStarted\\\":true}\"}", false)]
    [InlineData(2, "{\"externalMutationStarted\":false,\"operations\":[{\"retryEvidence\":{\"externalMutationStarted\":true}}]}", false)]
    [InlineData(2, "{\"externalMutationStarted\":false,\"currentFailure\":{\"externalMutationStarted\":true}}", false)]
    [InlineData(2, "{\"phase\":\"DespuesDeIniciarPlataforma\"}", false)]
    [InlineData(1, "resultado incompleto", false)]
    public void PreviousOrUnknownEffectsCannotBeErasedByALaterResult(int attempts, string result, bool expected)
    {
        var row = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Failed, Attempts = attempts, ResultJson = result };
        Assert.Equal(expected, ApplicationConnectorAccountRecipientAccessService.HasNoExternalSynchronizationMutation(row));
        Assert.Equal(!expected, AccessRemediationExecutionPolicy.HasPossibleExternalMutation(attempts, result));
    }

    [Fact]
    public void CompletedWorkWithNoAttemptDoesNotProveThatItWasNeverExecuted()
    {
        var row = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Completed, Attempts = 0, ResultJson = "{}" };
        Assert.False(ApplicationConnectorAccountRecipientAccessService.HasNoExternalSynchronizationMutation(row));
    }

    [Fact]
    public void ContradictoryRetryEvidenceCannotAuthorizeReplayOrAutomaticRecovery()
    {
        const string json = """
            {"externalMutationStarted":false,"retryEvidence":{"version":1,"transientFailure":true,
            "externalMutationStarted":true,"externalEffectPossible":false,"transactionRolledBack":true,"idempotentReplaySafe":true}}
            """;
        Assert.True(AccessRemediationExecutionPolicy.HasPossibleExternalMutation(2, json));
        Assert.False(AccessRemediationExecutionPolicy.CanReplaySafely(2, json));
        Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically(ExecutionQueueStatuses.Failed, json));
    }
}
