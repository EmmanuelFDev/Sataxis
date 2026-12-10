using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Serializa valores de auditoría sin persistir credenciales, secretos ni
/// cargas ilimitadas. La sanitización se aplica recursivamente, incluso cuando
/// una propiedad de configuración contiene JSON como texto.
/// </summary>
internal static class AuditValueSanitizer
{
    private const int MaximumAuditPayloadCharacters = 64 * 1024;
    private const string RedactedValue = "[REDACTED]";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = false,
        ReferenceHandler = ReferenceHandler.IgnoreCycles
    };

    private static readonly string[] SensitiveKeyFragments =
    {
        "password", "passwd", "pwd", "passwordhash", "secret", "token",
        "authorization", "apikey", "accesskey", "privatekey", "clientsecret",
        "connectionstring", "credential", "bindpassword", "smtppassword",
        "workerpassword", "seedpassword", "jwtsecret", "ciphertext",
        "encryptedvalue", "protectedvalue"
    };

    public static string Serialize(
        object? value
    )
    {
        if (value is null)
        {
            return "{}";
        }

        try
        {
            var source = JsonSerializer.SerializeToElement(value, SerializerOptions);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteSanitized(writer, source, null);
            }

            var sanitized = Encoding.UTF8.GetString(stream.ToArray());
            if (sanitized.Length <= MaximumAuditPayloadCharacters)
            {
                return sanitized;
            }

            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sanitized)))
                .ToLowerInvariant();
            return JsonSerializer.Serialize(new
            {
                truncated = true,
                originalSanitizedLength = sanitized.Length,
                sha256 = hash
            });
        }
        catch
        {
            return JsonSerializer.Serialize(new
            {
                serialization = "Unavailable",
                type = value.GetType().Name
            });
        }
    }

    private static void WriteSanitized(
        Utf8JsonWriter writer,
        JsonElement element,
        string? propertyName
    )
    {
        if (IsSensitiveKey(propertyName))
        {
            writer.WriteStringValue(RedactedValue);
            return;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    WriteSanitized(writer, property.Value, property.Name);
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteSanitized(writer, item, propertyName);
                }
                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                WriteSanitizedString(writer, element.GetString(), propertyName);
                break;

            case JsonValueKind.Number:
                element.WriteTo(writer);
                break;

            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;

            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static void WriteSanitizedString(
        Utf8JsonWriter writer,
        string? value,
        string? propertyName
    )
    {
        if (string.IsNullOrEmpty(value))
        {
            writer.WriteStringValue(value ?? string.Empty);
            return;
        }

        if (LooksLikeCredential(value))
        {
            writer.WriteStringValue(RedactedValue);
            return;
        }

        if (MayContainEmbeddedJson(propertyName, value)
            && TrySanitizeEmbeddedJson(value, out var embeddedSanitized))
        {
            writer.WriteStringValue(embeddedSanitized);
            return;
        }

        writer.WriteStringValue(value);
    }

    internal static bool IsSensitiveKey(
        string? propertyName
    )
    {
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            return false;
        }
        var normalized = new string(propertyName
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());
        return SensitiveKeyFragments.Any(normalized.Contains);
    }

    internal static bool LooksLikeCredential(
        string value
    )
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (trimmed.StartsWith("sataxis:dpapi:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // JWT compacto: tres segmentos Base64URL razonablemente largos.
        var jwtParts = trimmed.Split('.');
        if (jwtParts.Length == 3 && jwtParts.All(part => part.Length >= 8 && part.All(IsBase64UrlCharacter)))
        {
            return true;
        }

        // Cadenas de conexión y configuraciones planas con secreto.
        return trimmed.Contains("Password=", StringComparison.OrdinalIgnoreCase)
               || trimmed.Contains("Pwd=", StringComparison.OrdinalIgnoreCase)
               || trimmed.Contains("Client Secret=", StringComparison.OrdinalIgnoreCase)
               || trimmed.Contains("ApiKey=", StringComparison.OrdinalIgnoreCase)
               || trimmed.Contains("AccessToken=", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBase64UrlCharacter(
        char value
    )
    {
        return char.IsLetterOrDigit(value) || value is '-' or '_';
    }

    private static bool MayContainEmbeddedJson(
        string? propertyName,
        string value
    )
    {
        var trimmed = value.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('['))
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            return true;
        }

        return propertyName.Contains("config", StringComparison.OrdinalIgnoreCase)
               || propertyName.Contains("setting", StringComparison.OrdinalIgnoreCase)
               || propertyName.Contains("payload", StringComparison.OrdinalIgnoreCase)
               || propertyName.Contains("json", StringComparison.OrdinalIgnoreCase)
               || propertyName.Contains("metadata", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TrySanitizeEmbeddedJson(
        string value,
        out string sanitized
    )
    {
        sanitized = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(value, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64
            });

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteSanitized(writer, document.RootElement, null);
            }
            sanitized = Encoding.UTF8.GetString(stream.ToArray());
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
