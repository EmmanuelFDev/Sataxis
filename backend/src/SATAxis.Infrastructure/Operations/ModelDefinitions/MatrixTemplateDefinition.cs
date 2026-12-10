using System.Text.Json.Serialization;
using SATAxis.Application.Operations;
using SATAxis.Application.Matrices;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record MatrixTemplateDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Description,
    [property: JsonRequired] string MatrixType,
    [property: JsonRequired] Guid? TechnicalPlatformId,
    [property: JsonRequired] Guid? BusinessApplicationId,
    [property: JsonRequired] IReadOnlyList<MatrixTemplateFieldDefinition> Fields)
{
    public static MatrixTemplateDefinition From(PutMatrixTemplateRequest value) => new(
        value.Code,
        value.Name,
        value.Description,
        value.MatrixType,
        value.TechnicalPlatformId,
        value.BusinessApplicationId,
        value.Fields);

    public PutMatrixTemplateRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Code = Code,
        Name = Name,
        Description = Description,
        MatrixType = MatrixType,
        TechnicalPlatformId = TechnicalPlatformId,
        BusinessApplicationId = BusinessApplicationId,
        Fields = Fields
    };
}
