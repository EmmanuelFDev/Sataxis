using SATAxis.Application.Operations;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using System.Text.Json;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private const string OutstandingExternalEffectsKey = "sataxisOutstandingExternalEffects";
    private const string IdempotentReplaySafeKey = "sataxisIdempotentReplaySafe";
    private const string OriginalMutationOperationKey = "sataxisOriginalMutationOperation";

    internal static AccessRetryEvidence? PreviousExecutionEvidence(string json)
    {
        var evidence = AccessRemediationExecutionPolicy.ReadRetryEvidence(json, out _);
        return evidence is { ExternalMutationStarted: true } ? evidence
            : AccessRemediationExecutionPolicy.HasPossibleExternalMutation(0, json) ? new(1, false, true, true, null) : null;
    }

    internal static void RestoreRetryHistory(Dictionary<string, string> payload, string previousResult)
    {
        if (PreviousExecutionEvidence(previousResult) is not { } previous) return;
        payload["externalMutationStarted"] = "true";
        payload[OutstandingExternalEffectsKey] = previous.CanRepeatWithoutExternalResolution ? "false" : "true";
        payload[IdempotentReplaySafeKey] = previous.CanReplaySafely ? "true" : "false";
    }

    private static string PrePlatformFailureResult(string message, AccessRetryEvidence? previous)
        => JsonSerializer.Serialize(new { message, error = message, phase = "AntesDePlataforma",
            externalMutationStarted = previous?.ExternalMutationStarted ?? false,
            retryEvidence = (previous ?? new AccessRetryEvidence(1, false, false, false, null)) with { TransientFailure = false } });

    private static SataxisExecutionException PreservePreviousFailure(SataxisExecutionException error,
        AccessRetryEvidence? previous, bool currentMutation)
    {
        if (previous is null) return error;
        var retryable = error.Retryable && !currentMutation && previous.CanReplaySafely;
        var evidence = previous with { TransientFailure = retryable,
            ExternalEffectPossible = previous.ExternalEffectPossible || currentMutation,
            IdempotentReplaySafe = !currentMutation && previous.IdempotentReplaySafe,
            TransactionRolledBack = currentMutation ? null : previous.TransactionRolledBack };
        return new(error.ErrorCode, error.Message, retryable, error.UserAction, error,
            JsonSerializer.Serialize(new { message = error.Message, failureCode = error.ErrorCode,
                externalMutationStarted = true, retryEvidence = evidence, currentFailure = error.ResultJson }), error.TechnicalDetails);
    }

    internal static bool HasOutstandingExternalEffects(IReadOnlyDictionary<string, string> payload)
        => payload.TryGetValue(OutstandingExternalEffectsKey, out var value)
            ? value != "false" : payload.GetValueOrDefault("externalMutationStarted") == "true";

    internal static PlatformExecutionResult TrackAttemptEffects(Dictionary<string, string> payload,
        int sequenceBeforeAttempt, bool outstandingBeforeAttempt, PlatformExecutionResult result)
    {
        var started = GetExternalMutationSequence(payload) > sequenceBeforeAttempt;
        var possible = outstandingBeforeAttempt || started && !(result.TransactionRolledBack == true && result.RollbackCoversOperation);
        payload[OutstandingExternalEffectsKey] = possible ? "true" : "false";
        if (started && !result.IdempotentReplaySafe) payload[IdempotentReplaySafeKey] = "false";
        return result with { ExternalMutationPossible = started };
    }

    internal static AccessRetryEvidence BuildRetryEvidence(PlatformExecutionResult result, IReadOnlyDictionary<string, string> payload)
    {
        var started = payload.GetValueOrDefault("externalMutationStarted") == "true";
        var possible = HasOutstandingExternalEffects(payload);
        return new(1, result.Retryable, started, possible, started && !possible ? true : result.TransactionRolledBack)
        { IdempotentReplaySafe = started && payload.GetValueOrDefault(IdempotentReplaySafeKey) == "true" };
    }

    internal static bool HasReplaySafety(Connector connector, TechnicalRole? role, TechnicalPermission? permission,
        TechnicalAccessRuntimeCommand? command, string operation, IReadOnlyDictionary<string, string> payload)
    {
        var normalized = NormalizeOperation(operation);
        if (normalized is not ("Grant" or "Revoke" or "Rollback") || payload.GetValueOrDefault(OriginalMutationOperationKey) != normalized)
            return false;
        if (connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap)
            return AccessOperationExecutionPolicy.HasNativeIdempotency(connector.TechnicalConnection.Type, normalized, null);
        if (connector.TechnicalConnection.Type is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine
                or TechnicalConnectionTypes.SqlServer
            && command?.IdempotencyMode == TechnicalPermissionIdempotencyModes.Executor) return true;
        return HasNativeTransactionalRollback(connector, role, permission, command, operation);
    }

    private static bool HasNativeTransactionalRollback(Connector connector, TechnicalRole? role, TechnicalPermission? permission,
        TechnicalAccessRuntimeCommand? command, string operation)
    {
        if (connector.TechnicalConnection.Type != TechnicalConnectionTypes.SqlServer) return false;
        try
        {
            var mechanism = ConnectorAccessMechanisms.Resolve(connector, permission?.AccessMechanismId ?? role?.AccessMechanismId,
                permission?.Action ?? role?.Action);
            return mechanism?.Kind is "SqlEntitlementTable" or "SqlDatabaseRole" or "SqlObjectGrant"
                && AccessOperationExecutionPolicy.HasNativeIdempotency(connector.TechnicalConnection.Type,
                    NormalizeOperation(operation), SelectTemplate(command, operation, connector), mechanism.Kind);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return false; }
    }
}
