using System.Text.Json;
using SATAxis.Application.Diagnostics;

namespace SATAxis.Application.Certification;

public static class CertificationAccessEvaluationEvidenceReader
{
    public static ExternalOperationErrorDiagnostic? ReadDiagnostic(string? json)
    {
        using var document = Parse(json);
        if (document is null || !TryGetProperty(document.RootElement, "diagnostic", out var value)
            || value.ValueKind != JsonValueKind.Object) return null;
        try
        {
            return value.Deserialize<ExternalOperationErrorDiagnostic>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException) { return null; }
    }

    public static string ReadEvaluationReasonCode(
        string? json
    )
    {
        using var document = Parse(json);
        return TryReadString(document?.RootElement, "evaluationReasonCode") ?? string.Empty;
    }

    public static string ReadConnectorName(string? json)
    {
        using var document = Parse(json);
        return TryReadString(document?.RootElement, "connectorName") ?? string.Empty;
    }

    public static CertificationRecipientResolutionSnapshot? ReadRecipientResolution(
        string? json
    )
    {
        using var document = Parse(json);
        if (document is null
            || !TryGetProperty(document.RootElement, "recipientResolution", out var value)
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<CertificationRecipientResolutionSnapshot>(
                value.GetRawText(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch
        {
            return null;
        }
    }

    private static JsonDocument? Parse(
        string? json
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(json);
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadString(
        JsonElement? root,
        string name
    )
    {
        return root.HasValue && TryGetProperty(root.Value, name, out var value)
            ? value.GetString()
            : null;
    }

    private static bool TryGetProperty(
        JsonElement root,
        string name,
        out JsonElement value
    )
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in root.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
