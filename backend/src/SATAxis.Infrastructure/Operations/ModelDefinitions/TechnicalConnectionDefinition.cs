using System.Text.Json;
using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TechnicalConnectionDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Type,
    [property: JsonRequired] Guid TechnicalPlatformId,
    [property: JsonRequired] string Status,
    [property: JsonRequired] string Description,
    [property: JsonRequired] JsonElement Configuration,
    [property: JsonRequired] IReadOnlyDictionary<string, string> Credentials)
{
    public static TechnicalConnectionDefinition From(PutTechnicalConnectionRequest value) => new(
        value.Code,
        value.Name,
        value.Type,
        value.TechnicalPlatformId,
        value.Status,
        value.Description,
        value.Configuration,
        (value.Credentials ?? []).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value is "[CONFIGURED]" or "[NOT_CONFIGURED]"
                ? pair.Value : "[REPLACEMENT_PENDING]"));

    public PutTechnicalConnectionRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Code = Code,
        Name = Name,
        Type = Type,
        TechnicalPlatformId = TechnicalPlatformId,
        Status = Status,
        Description = Description,
        Configuration = Configuration,
        Credentials = Credentials.ToDictionary(pair => pair.Key, pair => pair.Value)
    };
}
