using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

// Recupera una declaración que ya pertenecía a la propuesta aprobada. No deduce
// idempotencia del texto de un error ni certifica el resultado físico anterior.
internal sealed record FrozenIdempotentReplayEvidence(string QueueResult, string TaskResult, string OperationHash)
{
    internal static bool HasLegacyMutation(string json)
    {
        try
        {
            var value = JsonNode.Parse(json) as JsonObject;
            return value is not null && !value.Any(x => x.Key.Equals("retryEvidence", StringComparison.OrdinalIgnoreCase))
                && !value.Any(x => x.Key.Equals("externalOutcomeRecovery", StringComparison.OrdinalIgnoreCase) && x.Value is not null)
                && value.Any(x => x.Key.Equals("externalMutationStarted", StringComparison.OrdinalIgnoreCase)
                    && x.Value is JsonValue flag && flag.TryGetValue<bool>(out var started) && started);
        }
        catch (JsonException) { return false; }
    }

    internal static FrozenIdempotentReplayEvidence? Create(ExecutionQueueItem item, AccessRemediationTask task, string? type)
    {
        if (item.Status != ExecutionQueueStatuses.Failed || task.Status != AccessRemediationStatuses.Failed
            || !HasLegacyMutation(item.ResultJson) || !HasLegacyMutation(task.ResultSummary)) return null;
        return CreateCore(item, task, type, item.ResultJson, task.ResultSummary, transient: false);
    }

    // Sólo se llama después de acreditar la pérdida de la reserva. El snapshot
    // garantiza repetibilidad, no ausencia de efectos ni rollback del intento perdido.
    internal static FrozenIdempotentReplayEvidence? CreateForLostLease(
        ExecutionQueueItem item, AccessRemediationTask task, string? type, string uncertainResult)
    {
        if (item.Status != ExecutionQueueStatuses.Running || task.Status != AccessRemediationStatuses.Running
            || item.CancelRequested || item.PauseRequested || task.ApprovalCount < task.RequiredApprovalCount
            || !CanPreserveHistory(item, item.ResultJson) || !CanPreserveHistory(item, task.ResultSummary)) return null;
        return CreateCore(item, task, type, uncertainResult, uncertainResult, transient: true);
    }

    private static bool CanPreserveHistory(ExecutionQueueItem item, string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return true;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject value
                || value.Any(x => x.Key.Equals("externalOutcomeRecovery", StringComparison.OrdinalIgnoreCase) && x.Value is not null))
                return false;
            return !value.Any(x => x.Key.Equals("retryEvidence", StringComparison.OrdinalIgnoreCase))
                || AccessRemediationExecutionPolicy.GetRetryBlockReason(item.JobType,
                    ExecutionQueueStatuses.Failed, item.Attempts, item.WaitingReasonCode, json) is null;
        }
        catch (JsonException) { return false; }
    }

    private static FrozenIdempotentReplayEvidence? CreateCore(ExecutionQueueItem item, AccessRemediationTask task,
        string? type, string queueResult, string taskResult, bool transient)
    {
        if (task.IsDryRunOnly || item.EntityId != task.Id || item.EntityType != nameof(AccessRemediationTask)
            || item.JobType is not (ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
            || type is not (TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.ActiveDirectoryLdap
                or TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine)) return null;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(task.EffectiveOperationSnapshotJson)));
        if (!hash.Equals(task.EffectiveOperationHash, StringComparison.Ordinal)) return null;
        try
        {
            using var document = JsonDocument.Parse(task.EffectiveOperationSnapshotJson);
            var root = document.RootElement;
            var effective = root.TryGetProperty("EffectiveOperation", out var wrapped) ? wrapped : root;
            var definition = effective.Deserialize<Definition>();
            if (definition is null || definition.IdempotencyMode != TechnicalPermissionIdempotencyModes.Executor
                || definition.ExecutionMode != TechnicalPermissionExecutionModes.Automatic
                || definition.Operation is not ("Grant" or "Revoke" or "Rollback")
                || definition.Operation != AccessRemediationTaskService.NormalizeRemediationOperation(task.RemediationType, task.RecommendedAction)
                || definition.ConnectorId != task.ConnectorId
                || definition.TargetId is not > 0 || definition.ConnectorId is not > 0
                || string.IsNullOrWhiteSpace(definition.AccessDefinitionFingerprint) || string.IsNullOrWhiteSpace(definition.AuthorizationFingerprint)
                || string.IsNullOrWhiteSpace(definition.TemplateHash)
                || !(definition.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission && definition.TargetId == task.TechnicalPermissionId
                    || definition.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole && definition.TargetId == task.TechnicalRoleId)
                // Sin evidencia nueva no se puede descartar que haya corrido una compensación.
                || HasPossibleCompensation(definition))
                return null;
            var evidence = new AccessRetryEvidence(1, transient, true, true, null) { IdempotentReplaySafe = true };
            return new(Add(queueResult), Add(taskResult), hash);

            string Add(string json)
            {
                var value = JsonNode.Parse(json)!.AsObject();
                value["retryEvidence"] = JsonSerializer.SerializeToNode(evidence);
                value["idempotencyAuthorizationHash"] = hash;
                return value.ToJsonString();
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return null; }
    }

    private static bool HasPossibleCompensation(Definition definition)
    {
        if (definition.Rollback.ValueKind == JsonValueKind.Null) return false;
        if (!definition.RequiresIndependentVerification || definition.Rollback.ValueKind != JsonValueKind.Object
            || !definition.Rollback.TryGetProperty("ExecutionMode", out var mode)) return true;
        return mode.ValueKind != JsonValueKind.Null && (mode.ValueKind != JsonValueKind.String
            || mode.GetString() != TechnicalPermissionExecutionModes.Unavailable);
    }

    private sealed record Definition(
        [property: JsonRequired] string Operation,
        [property: JsonRequired] string? TargetKind,
        [property: JsonRequired] long? TargetId,
        [property: JsonRequired] long? ConnectorId,
        [property: JsonRequired] string? ExecutionMode,
        [property: JsonRequired] string? IdempotencyMode,
        [property: JsonRequired] string? AccessDefinitionFingerprint,
        [property: JsonRequired] string? AuthorizationFingerprint,
        [property: JsonRequired] string? TemplateHash,
        [property: JsonRequired] bool RequiresIndependentVerification,
        [property: JsonRequired] JsonElement Rollback);
}
