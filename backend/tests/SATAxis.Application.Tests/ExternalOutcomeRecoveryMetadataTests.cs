using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class ExternalOutcomeRecoveryMetadataTests
{
    [Theory, InlineData("{}"), InlineData("evidencia original"), InlineData("[]")]
    public void RecoveryRetainsHistoryAndDoesNotAuthorizeBlindRetry(string original)
    {
        var id = Guid.NewGuid();
        var proof = new ExternalOutcomeRecoveryInfo(1, id, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow,
            "huella del objetivo", false, "R", "Proceso terminado");
        var result = ExternalOutcomeRecoveryMetadata.Record(original, proof);
        Assert.Equal(proof, ExternalOutcomeRecoveryMetadata.Read(result, id));
        Assert.Null(ExternalOutcomeRecoveryMetadata.Read(result, Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => ExternalOutcomeRecoveryMetadata.Record(result, proof));
        using var document = JsonDocument.Parse(result);
        if (original != "{}") Assert.True(document.RootElement.TryGetProperty("resultBeforeRecovery", out _));
        // Sin marca negativa explícita, un intento iniciado sigue siendo incierto.
        Assert.NotNull(AccessRemediationExecutionPolicy.GetRetryBlockReason(ExecutionQueueTypes.AccessRemediationExecution,
            ExecutionQueueStatuses.Failed, 1, "", result));
    }

    [Theory, InlineData(""), InlineData(" \t ")]
    public void RecoveryStillRequiresANonemptyReason(string reason)
    {
        var proof = new ExternalOutcomeRecoveryInfo(1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow,
            "huella del objetivo", false, reason, "Proceso terminado");
        Assert.Throws<InvalidOperationException>(() => ExternalOutcomeRecoveryMetadata.Record("{}", proof));
    }
}
