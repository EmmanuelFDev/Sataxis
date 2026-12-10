using System.Text.Json;
using SATAxis.Application.DynamicQueries;

namespace SATAxis.Application.Common;

public static class PublicIdentifierInputValidator
{
    public static void RejectNumericEntityIdentifiers(
        JsonElement payload
    )
    {
        Visit(payload, string.Empty, null);
    }

    public static void RejectNumericEntityIdentifiers(
        object payload
    )
    {
        RejectNumericEntityIdentifiers(JsonSerializer.SerializeToElement(payload));
    }

    private static void Visit(
        JsonElement element,
        string path,
        string? propertyName
    )
    {
        if (propertyName is not null && IsIdentifierName(propertyName) && ContainsNumericIdentifier(element))
        {
            throw DynamicEntityQueryException.BadRequest(
                "PUBLIC_IDENTIFIER_INVALID",
                $"La propiedad '{propertyName}' debe recibir un identificador público válido y no un ID numérico interno.",
                path);
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                Visit(
                    property.Value,
                    string.IsNullOrEmpty(path) ? property.Name : $"{path}.{property.Name}",
                    property.Name);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                Visit(item, $"{path}[{index}]", null);
                index++;
            }
        }
    }

    private static bool ContainsNumericIdentifier(
        JsonElement value
    )
    {
        return value.ValueKind == JsonValueKind.Number
               || value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out _)
               || value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(ContainsNumericIdentifier);
    }

    private static bool IsIdentifierName(
        string propertyName
    )
    {
        if (IsContextualIdentifierName(propertyName))
        {
            return false;
        }

        return string.Equals(propertyName, "id", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("Ids", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsContextualIdentifierName(
        string propertyName
    )
    {
        return propertyName.EndsWith("ExternalId", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("ExternalIds", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("EmployeeId", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("EmployeeIds", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("TaxId", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("TaxIds", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("CorrelationId", StringComparison.OrdinalIgnoreCase)
               || propertyName.EndsWith("CorrelationIds", StringComparison.OrdinalIgnoreCase);
    }
}
