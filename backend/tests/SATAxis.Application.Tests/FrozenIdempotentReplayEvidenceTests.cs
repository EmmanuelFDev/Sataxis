using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class FrozenIdempotentReplayEvidenceTests
{
    [Theory]
    [InlineData(false, "Grant")]
    [InlineData(true, "Grant")]
    [InlineData(false, "Revoke")]
    [InlineData(true, "Revoke")]
    public void FrozenDeclarationAllowsManualReplayWithoutInventingRollbackOrAutomaticBudget(bool wrapped, string operation)
    {
        var (item, task) = Scenario(wrapped, operation);
        var evidence = FrozenIdempotentReplayEvidence.Create(item, task, TechnicalConnectionTypes.SqlServer);
        Assert.NotNull(evidence);
        Assert.Null(SATAxis.Application.Operations.AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(task.Status, evidence.TaskResult, false));
        Assert.True(SATAxis.Application.Operations.AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(3, evidence.QueueResult));
        Assert.False(SATAxis.Application.Operations.AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", evidence.QueueResult));
        Assert.DoesNotContain("retryEvidence", item.ResultJson);
        Assert.DoesNotContain("retryEvidence", task.ResultSummary);
        Assert.True(SATAxis.Infrastructure.Operations.ModelChangeAdmissionGuard.HoldsDestination(item, task));
        item.ResultJson = evidence.QueueResult;
        task.ResultSummary = evidence.TaskResult;
        Assert.True(SATAxis.Infrastructure.Operations.ModelChangeAdmissionGuard.HoldsDestination(item, task));
        Assert.True(SATAxis.Infrastructure.Operations.ModelChangeAdmissionGuard.TouchesDestination(
            [new(nameof(TechnicalPermission), 7, true)], null, task));
        Assert.False(SATAxis.Infrastructure.Operations.ModelChangeAdmissionGuard.TouchesDestination(
            [new(nameof(TechnicalPermission), 8, true)], null, task));
    }

    [Theory]
    [InlineData("Hash")]
    [InlineData("Target")]
    [InlineData("Operation")]
    [InlineData("Connector")]
    [InlineData("Idempotency")]
    [InlineData("Missing")]
    [InlineData("Compensation")]
    [InlineData("Resolved")]
    [InlineData("NewEvidence")]
    [InlineData("TaskRunning")]
    [InlineData("DryRun")]
    public void MissingChangedOrContradictoryDeclarationsNeverAuthorizeReplay(string conflict)
    {
        var (item, task) = Scenario(false);
        var definition = JsonNode.Parse(task.EffectiveOperationSnapshotJson)!.AsObject();
        switch (conflict)
        {
            case "Hash": task.EffectiveOperationHash = "otro"; break;
            case "Target": definition["TargetId"] = 99; break;
            case "Operation": definition["Operation"] = "Revoke"; break;
            case "Connector": definition["ConnectorId"] = 99; break;
            case "Idempotency": definition["IdempotencyMode"] = "None"; break;
            case "Missing": definition.Remove("RequiresIndependentVerification"); break;
            case "Compensation":
                definition["RequiresIndependentVerification"] = true;
                definition["Rollback"] = new JsonObject { ["ExecutionMode"] = "Automatic" }; break;
            case "Resolved": item.ResultJson = "{\"externalMutationStarted\":true,\"externalOutcomeRecovery\":{}}"; break;
            case "NewEvidence": item.ResultJson = "{\"externalMutationStarted\":true,\"retryEvidence\":null}"; break;
            case "TaskRunning": task.Status = "Running"; break;
            case "DryRun": task.IsDryRunOnly = true; break;
        }
        if (conflict is "Target" or "Operation" or "Connector" or "Idempotency" or "Missing" or "Compensation")
        { task.EffectiveOperationSnapshotJson = definition.ToJsonString(); SetHash(task); }
        Assert.Null(FrozenIdempotentReplayEvidence.Create(item, task, TechnicalConnectionTypes.SqlServer));
    }

    [Fact]
    public void SapRetainsItsOwnRecoveryProtocol()
    {
        var (item, task) = Scenario(false);
        Assert.Null(FrozenIdempotentReplayEvidence.Create(item, task, "Sap"));
    }

    [Theory]
    [InlineData(false, "SqlServer")]
    [InlineData(true, "ActiveDirectoryLdap")]
    [InlineData(false, "PowerShell")]
    [InlineData(true, "CommandLine")]
    public void LostLeaseCanRetryAutomaticallyWithoutPretendingThatItsExternalEffectWasResolved(bool wrapped, string type)
    {
        var (item, task) = Scenario(wrapped);
        item.Status = task.Status = "Running";
        item.ResultJson = "{}";
        task.ResultSummary = string.Empty;
        const string uncertain = "{\"externalMutationStarted\":true,\"phase\":\"ReservaPerdida\",\"previousResult\":\"{}\"}";
        var evidence = FrozenIdempotentReplayEvidence.CreateForLostLease(item, task, type, uncertain);
        Assert.NotNull(evidence);
        Assert.True(SATAxis.Application.Operations.AccessRemediationExecutionPolicy.CanRetryAutomatically("Failed", evidence.QueueResult));
        Assert.True(SATAxis.Application.Operations.AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(item.Attempts, evidence.QueueResult));
        Assert.Contains("ReservaPerdida", evidence.QueueResult);
        Assert.Contains("previousResult", evidence.QueueResult);
        Assert.Equal("{}", item.ResultJson);
        Assert.Empty(task.ResultSummary);
    }

    [Theory]
    [InlineData("Cancel")]
    [InlineData("Pause")]
    [InlineData("Approval")]
    [InlineData("Resolved")]
    [InlineData("Malformed")]
    [InlineData("UnknownEvidence")]
    [InlineData("ContradictoryEvidence")]
    public void LostLeaseNeverOverridesControlOrContradictoryHistory(string conflict)
    {
        var (item, task) = Scenario(false);
        item.Status = task.Status = "Running";
        item.ResultJson = "{}";
        task.ResultSummary = string.Empty;
        switch (conflict)
        {
            case "Cancel": item.CancelRequested = true; break;
            case "Pause": item.PauseRequested = true; break;
            case "Approval": task.RequiredApprovalCount = 1; break;
            case "Resolved": item.ResultJson = "{\"externalOutcomeRecovery\":{}}"; break;
            case "Malformed": task.ResultSummary = "{error"; break;
            case "UnknownEvidence": item.ResultJson = "{\"retryEvidence\":null}"; break;
            case "ContradictoryEvidence": item.ResultJson = JsonSerializer.Serialize(new { retryEvidence =
                new SATAxis.Application.Operations.AccessRetryEvidence(1, true, true, true, null) }); break;
        }
        Assert.Null(FrozenIdempotentReplayEvidence.CreateForLostLease(item, task, TechnicalConnectionTypes.SqlServer,
            "{\"externalMutationStarted\":true,\"phase\":\"ReservaPerdida\"}"));
    }

    private static (ExecutionQueueItem Item, AccessRemediationTask Task) Scenario(bool wrapped, string operation = "Grant")
    {
        var permission = new TechnicalPermission { Id = 7, ConnectorId = 9, Code = "PRUEBA" };
        var command = AccessImpactService.BuildRuntimeCommand(permission,
            [new TechnicalPermissionOperation { OperationType = operation, ExecutionMode = "Automatic", IdempotencyMode = "Executor" }], operation);
        var snapshot = AccessImpactService.BuildEffectiveOperationSnapshot(command, operation);
        var task = new AccessRemediationTask { Id = 13, ConnectorId = 9, TechnicalPermissionId = 7,
            Status = "Failed", RemediationType = $"GovernedPermission{operation}",
            RecommendedAction = operation == "Grant" ? "Asignar el Permiso Técnico a la Cuenta" : "Revocar el Permiso Técnico de la Cuenta",
            IsDryRunOnly = false, EffectiveOperationSnapshotJson = snapshot.Json,
            ResultSummary = "{\"externalMutationStarted\":true}" };
        if (wrapped)
            task.EffectiveOperationSnapshotJson = JsonSerializer.Serialize(new { EffectiveOperation = JsonNode.Parse(snapshot.Json), RoleResolution = new { } });
        SetHash(task);
        return (new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id, JobType = "AccessRemediationExecution",
            Status = "Failed", Attempts = 3, ResultJson = task.ResultSummary }, task);
    }

    private static void SetHash(AccessRemediationTask task)
        => task.EffectiveOperationHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(task.EffectiveOperationSnapshotJson)));
}
