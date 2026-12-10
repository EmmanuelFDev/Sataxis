using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SATAxis.Application.Notifications;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeReviewProjection
{
    // Se proyecta desde la fotografía original, nunca partiendo la cadena de presentación.
    private static NotificationValueDto? PresentValue(ChangeReferenceNames names, string property, JsonElement value)
    {
        if (property.Equals("sysMenuPermissionsJson", StringComparison.OrdinalIgnoreCase)) return PresentMenu(value);
        if (value.ValueKind != JsonValueKind.Array) return null;
        var singular = property.EndsWith("Ids", StringComparison.OrdinalIgnoreCase)
            || property.Equals("operationTypes", StringComparison.OrdinalIgnoreCase) ? property[..^1] : property;
        var records = value.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.Object);
        var items = value.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object
            ? PresentRecord(names, property, item)
            : new NotificationValueItemDto(PrimitiveKey(singular, item), Format(names, singular, item), []))
            .OrderBy(item => item.Text, StringComparer.Ordinal).ToArray();
        return new(records ? "Records" : "References", items);
    }

    private static NotificationValueItemDto PresentRecord(ChangeReferenceNames names, string collection, JsonElement item)
    {
        var properties = new List<NotificationValuePropertyDto>();
        var protectedContent = false;
        foreach (var property in Properties(item))
        {
            if (Metadata.Contains(property)) continue;
            // En esta fotografía Name concatena exactamente Cuenta, Aplicación y Conector.
            if (collection.Equals("destinations", StringComparison.OrdinalIgnoreCase)
                && property.Equals("name", StringComparison.OrdinalIgnoreCase)
                && new[] { "accountId", "businessApplicationId", "connectorId" }
                    .All(field => Property(item, field).ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))) continue;
            var label = Fields.GetValueOrDefault(property) ?? References.GetValueOrDefault(property) ?? Collections.GetValueOrDefault(property);
            var value = Property(item, property);
            if (label is not null)
                properties.Add(new(label, Format(names, property, value),
                    DateTimeFields.Contains(property) && value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out _)
                        ? "DateTime" : "Text"));
            else if (property.Equals("resource", StringComparison.OrdinalIgnoreCase) || property.Equals("configuration", StringComparison.OrdinalIgnoreCase))
            {
                var nested = PresentRecord(names, property, value);
                properties.AddRange(nested.Properties);
                protectedContent |= nested.HasProtectedContent;
            }
            else protectedContent = true;
        }
        return new(RecordKey(collection, item), FormatObject(names, item), properties, protectedContent);
    }

    private static string? PrimitiveKey(string property, JsonElement value)
        => value.ValueKind is JsonValueKind.String or JsonValueKind.Number
            ? OpaqueKey(property + ":" + value.GetRawText()) : null;

    private static string? RecordKey(string collection, JsonElement value)
    {
        string[] fields = collection.ToLowerInvariant() switch
        {
            "destinations" => ["accountId", "businessApplicationId", "connectorId"],
            "recipients" => ["applicationId", "connectorId"],
            "positions" => ["positionId"],
            "operations" => ["operationType"],
            "rolerelations" => ["contributingTechnicalRoleId"],
            _ => ["id"]
        };
        var parts = fields.Select(field => Property(value, field)).ToArray();
        return parts.Any(part => part.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)) ? null
            : OpaqueKey(collection + ":" + string.Join("|", parts.Select(part => part.GetRawText())));
    }

    private static string OpaqueKey(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static NotificationValueDto? PresentMenu(JsonElement value)
    {
        var json = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (!SATAxis.Application.Operations.SysMenuPermissionsDocument.IsValid(json)) return null;
        using var document = JsonDocument.Parse(json!);
        if (!document.RootElement.TryGetProperty("permissions", out var permissions)) return null;
        return new("Records", permissions.EnumerateArray().Select(permission =>
        {
            var key = permission.GetProperty("menuKey").GetString()!;
            return new NotificationValueItemDto(OpaqueKey("menu:" + key), MenuLabel(key),
                [new("Acciones", MenuActions(permission))]) { Heading = MenuLabel(key) };
        }).OrderBy(item => item.Text, StringComparer.Ordinal).ToArray());
    }

    private static string MenuActions(JsonElement permission)
    {
        var actions = new List<string>();
        foreach (var (key, label) in new[] { ("view", "Ver"), ("create", "Crear"), ("edit", "Editar"), ("delete", "Eliminar"),
                     ("decide", "Decidir aprobaciones"), ("dispatch", "Enviar al Worker"),
                     ("retryDispatch", "Reintentar envío"), ("withdraw", "Retirar solicitud") })
            if (permission.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True) actions.Add(label);
        return actions.Count == 0 ? "Sin acciones habilitadas" : string.Join(", ", actions);
    }

    private static string MenuLabel(string key) => SATAxis.Application.Operations.SystemMenuPresentation.Label(key);
}
