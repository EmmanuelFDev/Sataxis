using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TechnicalPlatformDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Type,
    [property: JsonRequired] string Description,
    [property: JsonRequired] string Criticality,
    [property: JsonRequired] Guid? TechnicalOwnerPersonId,
    [property: JsonRequired] Guid? FunctionalOwnerPersonId,
    [property: JsonRequired] Guid? SecurityOwnerPersonId,
    [property: JsonRequired] string Environment,
    [property: JsonRequired] string Status)
{
    public static TechnicalPlatformDefinition From(SaveTechnicalPlatformRequest value) => new(
        value.Code, value.Name, value.Type, value.Description, value.Criticality, value.TechnicalOwnerPersonId, value.FunctionalOwnerPersonId, value.SecurityOwnerPersonId, value.Environment, value.Status);

    public SaveTechnicalPlatformRequest ToRequest() => new(
        Code, Name, Type, Description, Criticality, TechnicalOwnerPersonId, FunctionalOwnerPersonId, SecurityOwnerPersonId, Environment, Status);
}
