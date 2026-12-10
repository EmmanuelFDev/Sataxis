using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SATAxis.Application.Abstractions;

public static partial class ExecutionQueuePublicSerialization
{
    public static bool IsPrivateStateProperty(string name) =>
        name.Equals("workerCheckpointToken", StringComparison.OrdinalIgnoreCase)
        || name.Equals(SATAxis.Application.Operations.RecipientRetentionReviewCheckpoint.PropertyName, StringComparison.OrdinalIgnoreCase)
        || name.Equals("recipientRetentionReviewEntry", StringComparison.OrdinalIgnoreCase)
        || name.Equals(SATAxis.Application.Operations.ExecutionQueueCompletionCheckpoint.ResultProperty, StringComparison.OrdinalIgnoreCase)
        || name.Equals("logicalAccountWaitRecoveryEvidence", StringComparison.OrdinalIgnoreCase)
        || name.Equals("policyAccessReconciliationCheckpoint", StringComparison.OrdinalIgnoreCase)
        || name.Equals("policyActivationPopulationCheckpoint", StringComparison.OrdinalIgnoreCase)
        || name.Equals("formalRelationshipPopulationCheckpoint", StringComparison.OrdinalIgnoreCase)
        || name.Equals("approvalReevaluations", StringComparison.OrdinalIgnoreCase)
        || name.Equals("approvalTargetScopes", StringComparison.OrdinalIgnoreCase)
        || name.Equals(ApplicationConnectorDeletionCheckpoint.ResultProperty, StringComparison.OrdinalIgnoreCase);

    public static string SanitizeJson(
        string value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "{}";
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            using var stream = new MemoryStream();
            using var writer = new Utf8JsonWriter(stream);
            WriteElement(writer, document.RootElement);
            writer.Flush();
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException)
        {
            return SanitizeText(value);
        }
    }

    public static string SanitizeText(
        string value
    )
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : InternalReferenceRegex().Replace(
                value,
                match => match.Groups[1].Value.ToLowerInvariant() switch
                {
                    "accessremediationtask" => "tarea de cambio de acceso",
                    "position" => "Posición",
                    "laborrole" => "Rol laboral",
                    "sysuser" => "Usuario del sistema",
                    "technicalrole" => "Rol técnico",
                    "technicalpermission" => "Permiso técnico",
                    _ => match.Groups[1].Value
                }
            );
    }

    private static void WriteElement(
        Utf8JsonWriter writer,
        JsonElement element
    )
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    // Los diccionarios de alcance son checkpoints privados, no referencias públicas.
                    if (IsPrivateStateProperty(property.Name)
                        || ((property.Name.Equals("PersonScopes", StringComparison.OrdinalIgnoreCase)
                          || property.Name.Equals("reconciliationScopes", StringComparison.OrdinalIgnoreCase))
                         && property.Value.ValueKind == JsonValueKind.Object
                         && property.Value.EnumerateObject().Any(x => long.TryParse(x.Name, out _)))
                        || IsInternalIdentifier(property.Name, property.Value))
                    {
                        continue;
                    }

                    writer.WritePropertyName(property.Name);
                    WriteElement(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteElement(writer, item);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                var text = element.GetString()!;
                var trimmed = text.TrimStart();
                writer.WriteStringValue(trimmed.StartsWith('{') || trimmed.StartsWith('[')
                    ? SanitizeJson(text)
                    : SanitizeText(text));
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static bool IsInternalIdentifier(
        string name,
        JsonElement value
    )
    {
        var normalized = name.Trim();
        if (normalized.Equals("numericId", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("numberId", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("internalId", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var identifierName = normalized.Equals("id", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith("Ids", StringComparison.OrdinalIgnoreCase);

        if (!identifierName)
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return true;
        }

        return value.ValueKind == JsonValueKind.Array
            && value.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.Number);
    }

    [GeneratedRegex(@"(?i)\b(AccessRemediationTask|Position|LaborRole|SysUser|TechnicalRole|TechnicalPermission|trabajo|tarea|worker|persona|cuenta-conexi[oó]n t[eé]cnica|conexi[oó]n t[eé]cnica|cuenta-conector|cuenta|conector|recurso t[eé]cnico|campa[nñ]a|entidad(?:\s+[a-z0-9_.-]+)?)\s*#\d+")]
    private static partial Regex InternalReferenceRegex();
}
