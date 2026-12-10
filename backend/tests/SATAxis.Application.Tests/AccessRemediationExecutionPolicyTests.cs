using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessRemediationExecutionPolicyTests
{
    [Theory]
    [InlineData("{}", false)]
    [InlineData("no es JSON", false)]
    [InlineData("[]", false)]
    [InlineData("{\"externalMutationStarted\":false}", true)]
    [InlineData("{\"externalMutationStarted\":true}", false)]
    [InlineData("{\"externalMutationStarted\":\"false\"}", false)]
    [InlineData("{\"phase\":\"AntesDePlataforma\"}", true)]
    [InlineData("{\"phase\":\"DespuesDeIniciarPlataforma\"}", false)]
    [InlineData("{\"resultJson\":\"{\\\"externalMutationStarted\\\":false}\"}", true)]
    [InlineData("{\"result\":{\"externalMutationStarted\":false}}", true)]
    [InlineData("{\"externalMutationStarted\":false,\"result\":{\"externalMutationStarted\":true}}", false)]
    [InlineData("{\"payload\":{\"externalMutationStarted\":false}}", false)]
    public void RetryRequiresExplicitEvidenceBeforeExternalMutation(string json, bool expected)
    {
        Assert.Equal(expected, AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(json));
        var reason = AccessRemediationExecutionPolicy.GetRetryBlockReason(
            ExecutionQueueTypes.AccessRemediationExecution, ExecutionQueueStatuses.Failed, 1, "", json);
        Assert.Equal(!expected, reason is not null);
        Assert.Equal(!expected, AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(
            AccessRemediationStatuses.Failed, json, false) is not null);
        Assert.Null(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(
            AccessRemediationStatuses.Failed, json, true));
        Assert.Null(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(
            AccessRemediationStatuses.Approved, json, false));
    }

    [Theory]
    [InlineData(0, "{}", false)]
    [InlineData(1, "{}", true)]
    [InlineData(1, "no es JSON", true)]
    [InlineData(0, "{\"externalMutationStarted\":true}", true)]
    [InlineData(1, "{\"externalMutationStarted\":false}", false)]
    [InlineData(1, "{\"externalMutationStarted\":false,\"result\":{\"externalMutationStarted\":true}}", true)]
    public void HistoricalExecutionRequiresKnownPhaseAfterAnAttempt(int attempts, string result, bool possible)
        => Assert.Equal(possible, AccessRemediationExecutionPolicy.HasPossibleExternalMutation(attempts, result));

    [Theory]
    [InlineData(ExecutionQueueStatuses.Cancelled)]
    [InlineData(ExecutionQueueStatuses.Completed)]
    [InlineData(ExecutionQueueStatuses.Paused)]
    public void TerminalOrPausedAccessWorkCannotBeReactivatedThroughRetry(string status)
        => Assert.NotNull(AccessRemediationExecutionPolicy.GetRetryBlockReason(
            ExecutionQueueTypes.AccessRemediationExecution, status, 0, "", "{}"));

    [Theory]
    [InlineData(AccessRemediationFailureCodes.IdentityNotFound)]
    [InlineData(AccessRemediationFailureCodes.IdentityQueryFailed)]
    [InlineData(AccessRemediationFailureCodes.IdentityUnverified)]
    [InlineData(AccessRemediationFailureCodes.IdentityConflict)]
    [InlineData(AccessRemediationFailureCodes.IdentityRecreated)]
    [InlineData(AccessRemediationFailureCodes.IdentityConfigurationMissing)]
    [InlineData(AccessRemediationFailureCodes.ObservationFailed)]
    [InlineData(AccessRemediationFailureCodes.SapAssignmentOriginChangeUnsupported)]
    [InlineData(AccessRemediationFailureCodes.SapRoleNotFound)]
    public void ExternalPrerequisiteFailuresAllowOnlySafeManualRetry(string code)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            externalMutationStarted = false,
            operations = new[] { new { Status = "Failed", FailureCode = code } }
        });
        Assert.Equal(code, AccessRemediationFailureCodes.GetManualRetryFailureCode(json));
        Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", json));
        Assert.False(AccessRemediationExecutionPolicy.IsCompleted("Failed", false));
        Assert.Null(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason("Failed", json, false));
        var unknownPhase = System.Text.Json.JsonSerializer.Serialize(new { failureCode = code });
        Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", unknownPhase));
        Assert.NotNull(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason("Failed", unknownPhase, false));
    }

    [Theory]
    [InlineData("ExternalIdentityPending", 0, "{}", true)]
    [InlineData("ExternalObservationPending", 1, "{\"externalMutationStarted\":false}", true)]
    [InlineData("ExternalIdentityPending", 1, "{}", false)]
    [InlineData("ExternalObservationPending", 1, "{\"externalMutationStarted\":true}", false)]
    [InlineData("ExternalObservationPending", 0, "{\"externalMutationStarted\":true}", false)]
    [InlineData("", 0, "{}", false)]
    public void LegacyPauseRequiresSafePhaseAndNeverIncludesHumanPause(string reason, int attempts, string result, bool allowed)
        => Assert.Equal(allowed, AccessRemediationExecutionPolicy.GetRetryBlockReason(
            ExecutionQueueTypes.AccessRemediationExecution, "Paused", attempts, reason, result) is null);

    [Fact]
    public void InternalTransientFailureStillRetriesOnlyBeforeExternalMutation()
    {
        Assert.True(AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", "{\"externalMutationStarted\":false}"));
        Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", "{}"));
        Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", "{\"externalMutationStarted\":true}"));
    }

    [Theory]
    [InlineData(
        AccessRemediationStatuses.Verified,
        false,
        true)]
    [InlineData(
        AccessRemediationStatuses.Cancelled,
        false,
        true)]
    [InlineData(
        AccessRemediationStatuses.Failed,
        true,
        true)]
    [InlineData(
        AccessRemediationStatuses.Failed,
        false,
        false)]
    public void CompletedOutcomeIncludesVerifiedCancelledAndDryRun(
        string status,
        bool isDryRun,
        bool expected
    )
    {
        Assert.Equal(
            expected,
            AccessRemediationExecutionPolicy.IsCompleted(
                status,
                isDryRun));
    }

    [Theory]
    [InlineData(
        AccessRemediationStatuses.PendingExecution,
        true)]
    [InlineData(
        AccessRemediationStatuses.Failed,
        true)]
    [InlineData(
        AccessRemediationStatuses.Running,
        true)]
    [InlineData(
        AccessRemediationStatuses.VerificationPending,
        true)]
    [InlineData(
        AccessRemediationStatuses.Verified,
        false)]
    [InlineData(
        AccessRemediationStatuses.Cancelled,
        false)]
    public void RetryableOutcomeIncludesOnlyTransientStates(
        string status,
        bool expected
    )
    {
        Assert.Equal(
            expected,
            AccessRemediationExecutionPolicy.IsRetryable(status));
    }

    [Fact]
    public void PermissionOperationIsResolvedFromTheQueueJobType()
    {
        Assert.Equal(
            TechnicalPermissionOperationTypes.Revoke,
            AccessRemediationExecutionPolicy.ResolveTechnicalPermissionOperation(
                ExecutionQueueTypes.RevokePermission));
        Assert.Equal(
            TechnicalPermissionOperationTypes.Grant,
            AccessRemediationExecutionPolicy.ResolveTechnicalPermissionOperation(
                ExecutionQueueTypes.GrantPermission));
    }
}
