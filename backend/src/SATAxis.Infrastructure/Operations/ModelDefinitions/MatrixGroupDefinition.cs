using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record MatrixGroupDefinition(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Description)
{
    public static MatrixGroupDefinition From(PutMatrixGroupRequest value) => new(
        value.Name,
        value.Description);

    public PutMatrixGroupRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Name = Name,
        Description = Description
    };
}
