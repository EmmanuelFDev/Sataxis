using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class OperationalRecoveryMetadataTests
{
    [Fact]
    public void RecoveringOperabilityPreservesFailureAndDoesNotAuthorizeRepeatingAnUncertainWrite()
    {
        var jobId = Guid.NewGuid();
        const string failure = "{\"externalMutationStarted\":true,\"errorCode\":\"ORIGINAL_FAILURE\",\"resultJson\":\"evidencia anterior\"}";
        var result = OperationalRecoveryMetadata.Record(failure, Decision(jobId));

        using var document = JsonDocument.Parse(result);
        Assert.True(document.RootElement.GetProperty("externalMutationStarted").GetBoolean());
        Assert.Equal("ORIGINAL_FAILURE", document.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal("evidencia anterior", document.RootElement.GetProperty("resultJson").GetString());
        Assert.True(OperationalRecoveryMetadata.IsRecovered(result, jobId));
        Assert.NotNull(AccessRemediationExecutionPolicy.GetRetryBlockReason(
            ExecutionQueueTypes.AccessRemediationExecution, ExecutionQueueStatuses.Failed, 1, "", result));
        Assert.NotNull(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason("Failed", result, false));
    }

    [Fact]
    public void ARecoveryDecisionCannotReleaseAnotherJobOrReplaceAnExistingDecision()
    {
        var jobId = Guid.NewGuid();
        var original = Decision(jobId);
        var result = OperationalRecoveryMetadata.Record("{}", original);

        Assert.Null(OperationalRecoveryMetadata.Read(result, Guid.NewGuid()));
        Assert.Equal(original, OperationalRecoveryMetadata.Read(result, jobId));
        Assert.Throws<InvalidOperationException>(() => OperationalRecoveryMetadata.Record(result,
            original with { Reason = "Otro motivo que no debe sustituir la decisión." }));
        Assert.Equal(original, OperationalRecoveryMetadata.Read(result, jobId));
    }

    [Theory]
    [InlineData("texto del resultado original")]
    [InlineData("[1,2,3]")]
    [InlineData("\"resultado externo\"")]
    public void RecoveryRetainsOriginalEvidenceWhenItIsNotAJsonObject(string previous)
    {
        var jobId = Guid.NewGuid();
        var result = OperationalRecoveryMetadata.Record(previous, Decision(jobId));
        using var document = JsonDocument.Parse(result);
        Assert.True(document.RootElement.TryGetProperty("resultBeforeRecovery", out var original));
        Assert.NotEqual(JsonValueKind.Null, original.ValueKind);
        Assert.NotNull(OperationalRecoveryMetadata.Read(result, jobId));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("no es json")]
    [InlineData("{\"operationalRecovery\":null}")]
    [InlineData("{\"operationalRecovery\":[]}")]
    public void MissingOrMalformedDecisionNeverReleasesAnEntity(string json)
        => Assert.Null(OperationalRecoveryMetadata.Read(json, Guid.NewGuid()));

    [Theory]
    [InlineData("version", "99")]
    [InlineData("recoveredBySysUserId", "\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("reason", "\"\"")]
    [InlineData("reason", "\"   \"")]
    [InlineData("incidentsRemainOpen", "false")]
    public void ADecisionWithoutItsOriginalAuthorityOrOpenIncidentIsNotOperationalRecovery(string property, string replacement)
    {
        var jobId = Guid.NewGuid();
        var json = JsonNode.Parse(OperationalRecoveryMetadata.Record("{}", Decision(jobId)))!.AsObject();
        json[OperationalRecoveryMetadata.PropertyName]![property] = JsonNode.Parse(replacement);
        Assert.Null(OperationalRecoveryMetadata.Read(json.ToJsonString(), jobId));
    }

    private static OperationalRecoveryInfo Decision(Guid jobId) => new(
        OperationalRecoveryMetadata.CurrentVersion, jobId, Guid.NewGuid(), DateTimeOffset.UtcNow,
        "Se recupera la edición conservando la incidencia externa pendiente.", "Failed", true);

    [Theory, InlineData("R"), InlineData("breve")]
    public void AShortNonemptyReasonRemainsAValidAuditedRecovery(string reason)
    {
        var id = Guid.NewGuid();
        var decision = Decision(id) with { Reason = reason };
        var result = OperationalRecoveryMetadata.Record("{\"error\":\"Fallo original\"}", decision);
        Assert.Equal(decision, OperationalRecoveryMetadata.Read(result, id));
        Assert.True(OperationalRecoveryMetadata.IsRecovered(result, id));
    }

    [Theory, InlineData(""), InlineData(" \t ")]
    public void AnEmptyReasonCannotBeRecordedAsRecovery(string reason)
    {
        var decision = Decision(Guid.NewGuid()) with { Reason = reason };
        Assert.Throws<ArgumentException>(() => OperationalRecoveryMetadata.Record("{}", decision));
    }

    [Theory, InlineData("Failed", 0, 0, "RequiresAttention"), InlineData("Completed", 0, 0, "RequiresAttention"),
        InlineData("Failed", 1, 0, "DerivedWorkRunning"), InlineData("Completed", 1, 0, "DerivedWorkRunning"),
        InlineData("Failed", 0, 1, "PendingVerification"), InlineData("Completed", 0, 1, "PendingVerification")]
    public void RecoveredHistoryDistinguishesActiveRetriesFromFailedResults(
        string status, int active, int verification, string expectedState)
    {
        var root = new ExecutionQueueItem { Status = status, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(OrganizationUnit), EntityId = 1, EntitySequence = 1,
            WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode, PayloadJson = "{}" };
        root.ResultJson = OperationalRecoveryMetadata.Record("{}", Decision(root.PublicId));
        var summary = GovernedOperationSummaryFactory.Create(root, Guid.NewGuid(), null, null,
            new(1, active, 1, 0, 0) { VerificationPending = verification });
        Assert.Equal(status, root.Status); Assert.Equal(1, summary.ChildSummary.Failed);
        Assert.NotNull(summary.OperationalRecovery); Assert.False(summary.BlocksEntityOperations);
        Assert.True(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.Equal(expectedState, summary.PresentationState);
    }

    [Fact]
    public void AResolvedFailureReservationDoesNotPretendThatItsRetryIsStillRunning()
    {
        var root = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Completed,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(OrganizationUnit),
            EntityId = 1, EntitySequence = 1, WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode,
            PayloadJson = "{}" };
        root.ResultJson = OperationalRecoveryMetadata.Record("{}", Decision(root.PublicId));

        var summary = GovernedOperationSummaryFactory.Create(root, Guid.NewGuid(), null, null,
            new(9, 9, 9, 0, 0), [ExecutionQueueStatuses.Failed]);

        Assert.Equal("RequiresAttention", summary.PresentationState);
        Assert.DoesNotContain("reintentando", summary.Summary, StringComparison.OrdinalIgnoreCase);
    }
}
