using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

public sealed class StrictQueryEnumJsonConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    public override TEnum Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"El valor de {typeof(TEnum).Name} debe ser un texto.");
        }

        var raw = reader.GetString();
        if (!string.IsNullOrWhiteSpace(raw)
            && Enum.TryParse<TEnum>(raw, ignoreCase: true, out var value)
            && Enum.IsDefined(value))
        {
            return value;
        }

        throw new JsonException($"El valor '{raw}' no es válido para {typeof(TEnum).Name}.");
    }

    public override void Write(
        Utf8JsonWriter writer,
        TEnum value,
        JsonSerializerOptions options
    )
    {
        writer.WriteStringValue(value.ToString().ToUpperInvariant());
    }
}
