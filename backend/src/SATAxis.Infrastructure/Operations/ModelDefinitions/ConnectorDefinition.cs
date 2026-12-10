using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConnectorDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] Guid TechnicalConnectionId,
    [property: JsonRequired] Guid? TechnicalOwnerPersonId,
    [property: JsonRequired] string Status,
    [property: JsonRequired] string Description,
    [property: JsonRequired] bool ReadOnlyMode,
    [property: JsonRequired] bool SupportsRemediation,
    [property: JsonRequired] ConnectorConfigurationDefinition Configuration)
{
    public static ConnectorDefinition From(PutConnectorRequest value) => new(
        value.Code,
        value.Name,
        value.TechnicalConnectionId,
        value.TechnicalOwnerPersonId,
        value.Status,
        value.Description,
        value.ReadOnlyMode,
        value.SupportsRemediation,
        ConnectorConfigurationDefinition.From(value.Configuration));

    public PutConnectorRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Code = Code,
        Name = Name,
        TechnicalConnectionId = TechnicalConnectionId,
        TechnicalOwnerPersonId = TechnicalOwnerPersonId,
        Status = Status,
        Description = Description,
        ReadOnlyMode = ReadOnlyMode,
        SupportsRemediation = SupportsRemediation,
        Configuration = Configuration.ToRequest()
    };
}
