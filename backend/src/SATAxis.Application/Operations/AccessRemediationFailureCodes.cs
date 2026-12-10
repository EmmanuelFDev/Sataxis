using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class AccessRemediationFailureCodes
{
    public const string IdentityNotFound = "EXTERNAL_IDENTITY_NOT_FOUND";
    public const string IdentityQueryFailed = "EXTERNAL_IDENTITY_QUERY_FAILED";
    public const string TransientIdentityQueryFailed = "EXTERNAL_IDENTITY_QUERY_TRANSIENT";
    public const string IdentityUnverified = "EXTERNAL_IDENTITY_UNVERIFIED";
    public const string IdentityConflict = "EXTERNAL_IDENTITY_CONFLICT";
    public const string IdentityRecreated = "EXTERNAL_IDENTITY_RECREATED";
    public const string IdentityConfigurationMissing = "EXTERNAL_IDENTITY_CONFIGURATION_MISSING";
    public const string ObservationFailed = "EXTERNAL_OBSERVATION_FAILED";
    public const string TransientObservationFailed = "EXTERNAL_OBSERVATION_TRANSIENT";
    public const string AccountRecipientRequired = "ACCOUNT_RECIPIENT_REQUIRED";
    public const string SapAssignmentOriginChangeUnsupported = "SAP_ASSIGNMENT_ORIGIN_CHANGE_UNSUPPORTED";
    public const string SapRoleNotFound = "SAP_ROLE_NOT_FOUND";

    public static string ForIdentity(string resolutionStatus) => resolutionStatus switch
    {
        AccountTechnicalConnectionResolutionStatuses.NotFound => IdentityNotFound,
        AccountTechnicalConnectionResolutionStatuses.TechnicalError => IdentityQueryFailed,
        AccountTechnicalConnectionResolutionStatuses.Conflict => IdentityConflict,
        AccountTechnicalConnectionResolutionStatuses.Recreated => IdentityRecreated,
        AccountTechnicalConnectionResolutionStatuses.PendingResolution => IdentityConfigurationMissing,
        _ => IdentityUnverified
    };

    // Un código de fallo describe la causa, no demuestra que repetir una modificación sea seguro.
    // La fase de ejecución se valida separadamente mediante AccessRemediationExecutionPolicy.
    public static string? GetManualRetryFailureCode(string resultJson)
    {
        try
        {
            using var document = JsonDocument.Parse(resultJson);
            return ReadCode(document.RootElement, 0);
        }
        catch (JsonException) { return null; }
    }

    private static string? ReadCode(JsonElement element, int depth)
    {
        if (depth > 8) return null;
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
                if (ReadCode(child, depth + 1) is { } code) return code;
        }
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals("failureCode", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String
                && property.Value.GetString() is IdentityNotFound or IdentityQueryFailed or IdentityUnverified
                    or IdentityConflict or IdentityRecreated or IdentityConfigurationMissing or ObservationFailed or AccountRecipientRequired
                    or SapAssignmentOriginChangeUnsupported or SapRoleNotFound)
                return property.Value.GetString();
            if (property.Name.Equals("operations", StringComparison.OrdinalIgnoreCase)
                || property.Name.Equals("result", StringComparison.OrdinalIgnoreCase))
                if (ReadCode(property.Value, depth + 1) is { } code) return code;
        }
        return null;
    }
}
