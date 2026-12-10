using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Common;

/// <summary>Normaliza sólo instantes tipados durante la comparación de contratos de edición.</summary>
internal sealed class UtcInstantComparisonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.GetDateTimeOffset();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToUniversalTime());
}
