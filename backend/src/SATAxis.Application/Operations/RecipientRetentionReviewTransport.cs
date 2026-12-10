using System.Text.Json;
using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

/// <summary>Extrae sólo las instrucciones puntuales; el parser PATCH normal valida el resto.</summary>
public static class RecipientRetentionReviewTransport
{
    public static (JsonElement Payload, bool Review, string? GeneralVersion) Read(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object) throw new JsonException("La solicitud debe ser un objeto JSON.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var node = new JsonObject();
        var review = false;
        string? version = null;
        foreach (var property in payload.EnumerateObject())
        {
            if (!seen.Add(property.Name)) throw new JsonException("La solicitud contiene propiedades duplicadas.");
            if (property.Name.Equals("reviewExistingRecipients", StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new JsonException("Indique si desea revisar los vínculos existentes.");
                review = property.Value.GetBoolean();
            }
            else if (property.Name.Equals("recipientRetentionGeneralVersion", StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                    throw new JsonException("La versión de la regla general no es válida.");
                version = property.Value.GetString();
                if (version?.Length > 256) throw new JsonException("La versión de la regla general no es válida.");
            }
            else node[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        }
        return (JsonSerializer.SerializeToElement(node), review, version);
    }
}
