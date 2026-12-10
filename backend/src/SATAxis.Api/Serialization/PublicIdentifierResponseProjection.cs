using System.Text.Json;

namespace SATAxis.Api.Serialization;

public static class PublicIdentifierResponseProjection
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static JsonElement Project(
        object value
    )
    {
        var source = JsonSerializer.SerializeToElement(value, SerializerOptions);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteElement(writer, source);
        }

        using var document = JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length)));
        return document.RootElement.Clone();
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
                var properties = element.EnumerateObject().ToArray();
                var hasCanonicalId = properties.Any(property =>
                    string.Equals(property.Name, "id", StringComparison.OrdinalIgnoreCase)
                    && !IsNumericIdentifier(property.Name, property.Value));
                foreach (var property in properties)
                {
                    if (string.Equals(property.Name, "publicId", StringComparison.OrdinalIgnoreCase))
                    {
                        if (hasCanonicalId || IsNumericIdentifier(property.Name, property.Value))
                        {
                            continue;
                        }
                        writer.WritePropertyName("id");
                        WriteElement(writer, property.Value);
                        continue;
                    }
                    if (IsNumericIdentifier(property.Name, property.Value))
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
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static bool IsNumericIdentifier(
        string name,
        JsonElement value
    )
    {
        if (!IsIdentifierName(name))
        {
            return false;
        }
        if (value.ValueKind == JsonValueKind.Number)
        {
            return true;
        }
        if (value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }
        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var items = value.EnumerateArray().ToArray();
        return items.Length > 0
               && items.All(item => item.ValueKind is JsonValueKind.Number or JsonValueKind.Null);
    }

    private static bool IsIdentifierName(
        string name
    )
    {
        if (name.EndsWith("ExternalId", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("ExternalIds", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("EmployeeId", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("EmployeeIds", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("CorrelationId", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("CorrelationIds", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(name, "id", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith("Ids", StringComparison.OrdinalIgnoreCase);
    }
}
