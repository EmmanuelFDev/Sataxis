using System.Text.Json.Serialization;
using SATAxis.Application.Operations;
using SATAxis.Application.Matrices;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record SecurityMatrixDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Description,
    [property: JsonRequired] string MatrixType,
    [property: JsonRequired] Guid? TechnicalPlatformId,
    [property: JsonRequired] Guid? BusinessApplicationId,
    [property: JsonRequired] Guid? OrganizationUnitId,
    [property: JsonRequired] Guid? OwnerPersonId,
    [property: JsonRequired] DateTimeOffset? EffectiveFrom,
    [property: JsonRequired] DateTimeOffset? EffectiveTo,
    [property: JsonRequired] string Notes)
{
    public static SecurityMatrixDefinition From(PutSecurityMatrixRequest value) => new(
        value.Code,
        value.Name,
        value.Description,
        value.MatrixType,
        value.TechnicalPlatformId,
        value.BusinessApplicationId,
        value.OrganizationUnitId,
        value.OwnerPersonId,
        value.EffectiveFrom,
        value.EffectiveTo,
        value.Notes);

    public PutSecurityMatrixRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Code = Code,
        Name = Name,
        Description = Description,
        MatrixType = MatrixType,
        TechnicalPlatformId = TechnicalPlatformId,
        BusinessApplicationId = BusinessApplicationId,
        OrganizationUnitId = OrganizationUnitId,
        OwnerPersonId = OwnerPersonId,
        EffectiveFrom = EffectiveFrom,
        EffectiveTo = EffectiveTo,
        Notes = Notes
    };
}
