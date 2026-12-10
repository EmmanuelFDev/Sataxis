using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record SoDRuleDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Description,
    [property: JsonRequired] Guid? TechnicalPlatformId,
    [property: JsonRequired] Guid? BusinessApplicationId,
    [property: JsonRequired] Guid? FirstTechnicalRoleId,
    [property: JsonRequired] Guid? SecondTechnicalRoleId,
    [property: JsonRequired] Guid? FirstTechnicalPermissionId,
    [property: JsonRequired] Guid? SecondTechnicalPermissionId,
    [property: JsonRequired] string IncompatibilityType,
    [property: JsonRequired] string DefinitionSource,
    [property: JsonRequired] string Severity,
    [property: JsonRequired] bool RequiresAccessException,
    [property: JsonRequired] DateTimeOffset? ValidFrom,
    [property: JsonRequired] DateTimeOffset? ValidTo,
    [property: JsonRequired] string Status)
{
    public static SoDRuleDefinition From(PutSoDRuleRequest value) => new(
        value.Code,
        value.Name,
        value.Description,
        value.TechnicalPlatformId,
        value.BusinessApplicationId,
        value.FirstTechnicalRoleId,
        value.SecondTechnicalRoleId,
        value.FirstTechnicalPermissionId,
        value.SecondTechnicalPermissionId,
        value.IncompatibilityType,
        value.DefinitionSource,
        value.Severity,
        value.RequiresAccessException,
        value.ValidFrom,
        value.ValidTo,
        value.Status);

    public PutSoDRuleRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Code = Code,
        Name = Name,
        Description = Description,
        TechnicalPlatformId = TechnicalPlatformId,
        BusinessApplicationId = BusinessApplicationId,
        FirstTechnicalRoleId = FirstTechnicalRoleId,
        SecondTechnicalRoleId = SecondTechnicalRoleId,
        FirstTechnicalPermissionId = FirstTechnicalPermissionId,
        SecondTechnicalPermissionId = SecondTechnicalPermissionId,
        IncompatibilityType = IncompatibilityType,
        DefinitionSource = DefinitionSource,
        Severity = Severity,
        RequiresAccessException = RequiresAccessException,
        ValidFrom = ValidFrom,
        ValidTo = ValidTo,
        Status = Status
    };
}
