using System.Text.Json.Serialization;

namespace SATAxis.Application.Matrices;

/// <summary>Cabecera persistida de una versión de Matriz, independiente de las solicitudes HTTP.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SecurityMatrixHeaderDefinition(
    [property: JsonRequired] Guid MatrixGroupId,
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
    public static SecurityMatrixHeaderDefinition From(SaveSecurityMatrixRequest value) => new(
        value.MatrixGroupId, value.Code, value.Name, value.Description, value.MatrixType,
        value.TechnicalPlatformId, value.BusinessApplicationId, value.OrganizationUnitId, value.OwnerPersonId,
        value.EffectiveFrom, value.EffectiveTo, value.Notes);

    public SaveSecurityMatrixRequest ToRequest() => new(MatrixGroupId, Code, Name, Description, MatrixType,
        TechnicalPlatformId, BusinessApplicationId, OrganizationUnitId, OwnerPersonId, EffectiveFrom, EffectiveTo, Notes);
}
