using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class AccessRemediationExecutionPolicy
{
    public const string HistoricalExecutionRetryBlockReason =
        "La tarea tiene otra ejecución activa o más reciente; no se puede reintentar este trabajo histórico.";
    public const string TaskStateRetryBlockReason =
        "La tarea gobernada no admite repetir esta ejecución; revise su estado actual.";

    public static bool IsKnownBeforeExternalMutation(string resultJson)
        => ReadExternalMutation(resultJson, 0) == false;

    public static bool HasPossibleExternalMutation(int attempts, string resultJson)
    {
        var mutation = ReadExternalMutation(resultJson, 0);
        return mutation == true || (attempts > 0 && mutation != false);
    }

    public static bool HasUnresolvedExternalEffect(int attempts, string resultJson)
    {
        var evidence = ReadRetryEvidence(resultJson, out var supplied);
        return supplied ? evidence?.CanRepeatWithoutExternalResolution != true
            : HasPossibleExternalMutation(attempts, resultJson);
    }

    public static bool CanReplaySafely(int attempts, string resultJson)
    {
        var evidence = ReadRetryEvidence(resultJson, out var supplied);
        return supplied ? evidence?.CanReplaySafely == true : !HasPossibleExternalMutation(attempts, resultJson);
    }

    public static bool HasConfirmedNoExternalEffects(string resultJson)
        => ReadRetryEvidence(resultJson, out _)?.CanRepeatWithoutExternalResolution == true;

    // Estos ejecutores consultan la plataforma y revalidan la autoridad del destino.
    // La proyección interna se vuelve a confirmar bajo las reservas del modelo.
    public static bool IsReadOnlyRemediation(string? remediationType) =>
        remediationType == AccessRemediationTypes.RecipientClosureVerification
        || string.Equals(remediationType, "GovernedAccountResolveOrLink", StringComparison.OrdinalIgnoreCase)
        || string.Equals(remediationType, "GovernedApplicationConnectorAccountRecipientSynchronization", StringComparison.OrdinalIgnoreCase);

    public static string? GetTaskRetryBlockReason(string status, string resultJson, bool isDryRun, string? remediationType = null)
        => isDryRun || status != AccessRemediationStatuses.Failed ? null
            : AccessRemediationFailureCodes.GetManualRetryFailureCode(resultJson) == AccessRemediationFailureCodes.AccountRecipientRequired
                ? "Esta tarea conserva un destino sin Cuenta receptora. Resuelva el vínculo y solicite una sincronización nueva."
                : !IsReadOnlyRemediation(remediationType) && !CanReplaySafely(1, resultJson)
                    ? "La tarea fallida requiere verificar el estado real antes de repetir la modificación; su efecto externo es posible o desconocido."
                    : null;

    public static string? GetRetryBlockReason(string jobType, string status, int attempts, string waitingReasonCode, string resultJson,
        string? remediationType = null)
    {
        if (jobType is not (ExecutionQueueTypes.AccessRemediationExecution
            or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission))
            return null;

        var legacyExternalPause = status == ExecutionQueueStatuses.Paused && IsExternalPrerequisite(waitingReasonCode);
        if (status is not (ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Retry) && !legacyExternalPause)
            return "Esta operación no admite Reintentar en su estado actual. Una operación pausada debe reanudarse; una cancelada no se reactiva desde la cola.";

        // La verificación de cierre vuelve a validar su alcance y sólo ejecuta Query.
        // La autorización se deriva de la tarea persistida, nunca de una etiqueta de la cola.
        if (jobType == ExecutionQueueTypes.AccessRemediationExecution
            && IsReadOnlyRemediation(remediationType)) return null;
        return !CanReplaySafely(attempts, resultJson)
            ? "No se puede repetir la modificación: hubo un posible efecto externo o falta evidencia de su fase. Primero debe verificarse el estado real y resolverse la tarea gobernada."
            : null;
    }

    public static string? GetCancelBlockReason(string jobType, string status, int attempts, string resultJson)
    {
        if (status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            return "Este trabajo ya terminó y no admite cancelación.";
        if (status == ExecutionQueueStatuses.Running)
            return null; // El Worker recibe la solicitud y conserva la autoridad sobre la fase activa.
        if (jobType is ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
        {
            if (HasUnresolvedExternalEffect(attempts, resultJson))
                return "No se puede cancelar: el efecto externo es posible o desconocido. Primero verifique el estado real.";
        }
        return null;
    }

    public static bool IsExternalPrerequisite(string waitingReasonCode)
        => waitingReasonCode is ExecutionQueueWaitingReasonCodes.ExternalIdentityPending
            or ExecutionQueueWaitingReasonCodes.ExternalObservationPending;

    public static bool CanRetryAutomatically(string status, string resultJson)
    {
        if (!IsRetryable(status) || AccessRemediationFailureCodes.GetManualRetryFailureCode(resultJson) is not null) return false;
        var evidence = ReadRetryEvidence(resultJson, out var supplied);
        return supplied ? evidence is { TransientFailure: true, CanReplaySafely: true }
            : IsKnownBeforeExternalMutation(resultJson);
    }

    public static AccessRetryEvidence? ReadRetryEvidence(string json, out bool supplied)
    {
        supplied = false;
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            var property = document.RootElement.EnumerateObject().FirstOrDefault(value =>
                value.Name.Equals("retryEvidence", StringComparison.OrdinalIgnoreCase));
            if (property.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return null;
            supplied = true;
            var evidence = property.Value.Deserialize<AccessRetryEvidence>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var declared = document.RootElement.EnumerateObject().FirstOrDefault(value =>
                value.Name.Equals("externalMutationStarted", StringComparison.OrdinalIgnoreCase)).Value;
            if (declared.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || evidence is null || declared.GetBoolean() != evidence.ExternalMutationStarted) return null;
            return evidence is { Version: 1 } && ReadExternalMutation(json, 0) == evidence.ExternalMutationStarted
                && (!evidence.ExternalEffectPossible || evidence.ExternalMutationStarted)
                && (!evidence.IdempotentReplaySafe || evidence.ExternalMutationStarted) ? evidence : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool? ReadExternalMutation(string json, int depth)
    {
        if (depth > 8 || string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                var values = document.RootElement.EnumerateArray().Select(x => ReadExternalMutation(x.GetRawText(), depth + 1)).ToArray();
                return values.Any(x => x == true) ? true : values.Length > 0 && values.All(x => x == false) ? false : null;
            }
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            bool? observed = null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                bool? value = null;
                if (property.Name.Equals("externalMutationStarted", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    value = property.Value.GetBoolean();
                else if (property.Name.Equals("phase", StringComparison.OrdinalIgnoreCase)
                         && property.Value.ValueKind == JsonValueKind.String)
                    value = property.Value.GetString() switch
                    {
                        "AntesDePlataforma" => false,
                        "DespuesDeIniciarPlataforma" => true,
                        _ => null
                    };
                else if (property.Name.Equals("resultJson", StringComparison.OrdinalIgnoreCase)
                         || property.Name.Equals("result", StringComparison.OrdinalIgnoreCase)
                         || property.Name.Equals("operations", StringComparison.OrdinalIgnoreCase)
                         || property.Name.Equals("retryEvidence", StringComparison.OrdinalIgnoreCase)
                         || property.Name.Equals("currentFailure", StringComparison.OrdinalIgnoreCase))
                    value = ReadExternalMutation(property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString() ?? string.Empty : property.Value.GetRawText(), depth + 1);
                if (value == true) return true;
                if (value == false) observed = false;
            }
            return observed;
        }
        catch (JsonException) { return null; }
    }

    public static bool IsCompleted(
        string status,
        bool isDryRun
    )
    {
        return isDryRun
               || status.Equals(
                   AccessRemediationStatuses.Verified,
                   StringComparison.OrdinalIgnoreCase)
               || IsCancelled(status);
    }

    public static bool IsCancelled(
        string status
    )
    {
        return status.Equals(
            AccessRemediationStatuses.Cancelled,
            StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsRetryable(
        string status
    )
    {
        return status is AccessRemediationStatuses.PendingExecution
            or AccessRemediationStatuses.Failed
            or AccessRemediationStatuses.Running
            or AccessRemediationStatuses.VerificationPending;
    }

    public static string ResolveTechnicalPermissionOperation(
        string jobType
    )
    {
        return string.Equals(
            jobType,
            ExecutionQueueTypes.RevokePermission,
            StringComparison.OrdinalIgnoreCase)
            ? TechnicalPermissionOperationTypes.Revoke
            : TechnicalPermissionOperationTypes.Grant;
    }
}
