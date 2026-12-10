using System.Text.Json.Serialization;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TechnicalPermissionDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] Guid BusinessApplicationId,
    [property: JsonRequired] Guid ConnectorId,
    [property: JsonRequired] Guid? TechnicalAccessResourceId,
    [property: JsonRequired] TechnicalResourceDefinition? Resource,
    [property: JsonRequired] string Action,
    [property: JsonRequired] string? Description,
    [property: JsonRequired] string? Criticality,
    [property: JsonRequired] string? Status,
    [property: JsonRequired] IReadOnlyList<TechnicalPermissionOperationModel>? Operations,
    [property: JsonRequired] Guid? AccessMechanismId,
    [property: JsonRequired] string AccessRight)
{
    public static TechnicalPermissionDefinition From(SaveTechnicalPermissionModelRequest value) => new(
        value.Code,
        value.Name,
        value.BusinessApplicationId,
        value.ConnectorId,
        value.TechnicalAccessResourceId,
        TechnicalResourceDefinition.From(value.Resource),
        value.Action,
        value.Description,
        value.Criticality,
        value.Status,
        value.Operations,
        value.AccessMechanismId,
        value.AccessRight);

    public SaveTechnicalPermissionModelRequest ToRequest(string? rowVersion) => new(
        Code, Name, BusinessApplicationId, ConnectorId, TechnicalAccessResourceId, Resource?.ToPermissionRequest(), Action, Description, Criticality, Status, rowVersion, null, Operations)
    { AccessMechanismId = AccessMechanismId, AccessRight = AccessRight };
}
