using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Common;

public sealed class PatchRequestJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(PatchRequest<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(
            typeof(Converter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0]))!;

    private sealed class Converter<TPut> : JsonConverter<PatchRequest<TPut>> where TPut : PutRequest
    {
        public override bool HandleNull => true;

        public override PatchRequest<TPut> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return PartialUpdateContract<TPut>.Read(document.RootElement, options);
        }

        public override void Write(Utf8JsonWriter writer, PatchRequest<TPut> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteBase64String("rowVersion", value.RowVersion);
            if (value.OperationReason is not null)
                writer.WriteString("operationReason", value.OperationReason);
            writer.WritePropertyName("changes");
            value.Changes.WriteTo(writer);
            writer.WriteEndObject();
        }
    }
}
