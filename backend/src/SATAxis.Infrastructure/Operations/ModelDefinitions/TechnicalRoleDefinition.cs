using System.Text.Json.Serialization;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TechnicalRoleDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] Guid? BusinessApplicationId,
    [property: JsonRequired] Guid? ConnectorId,
    [property: JsonRequired] string? Description,
    [property: JsonRequired] string? Criticality,
    [property: JsonRequired] string? Status,
    [property: JsonRequired] IReadOnlyList<Guid>? TechnicalPermissionIds,
    [property: JsonRequired] string? MaterializationMode,
    [property: JsonRequired] string? DefaultTargetScope,
    [property: JsonRequired] Guid? TechnicalAccessResourceId,
    [property: JsonRequired] TechnicalResourceDefinition? Resource,
    [property: JsonRequired] IReadOnlyList<TechnicalRoleContributionDefinition>? RoleRelations,
    [property: JsonRequired] IReadOnlyList<TechnicalRoleOperationModel>? Operations,
    [property: JsonRequired] string Action,
    [property: JsonRequired] string AccessRight,
    [property: JsonRequired] Guid? AccessMechanismId)
{
    public static TechnicalRoleDefinition From(SaveTechnicalRoleModelRequest value) => new(
        value.Code,
        value.Name,
        value.BusinessApplicationId,
        value.ConnectorId,
        value.Description,
        value.Criticality,
        value.Status,
        value.TechnicalPermissionIds,
        value.MaterializationMode,
        value.DefaultTargetScope,
        value.TechnicalAccessResourceId,
        TechnicalResourceDefinition.From(value.Resource),
        value.RoleRelations?.Select(relation => new TechnicalRoleContributionDefinition(relation.ContributingTechnicalRoleId)).ToArray(),
        value.Operations ?? [],
        value.Action,
        value.AccessRight,
        value.AccessMechanismId);

    public SaveTechnicalRoleModelRequest ToRequest(string? rowVersion) => new(
        Code, Name, BusinessApplicationId, ConnectorId, Description, Criticality, Status, TechnicalPermissionIds, rowVersion, null, MaterializationMode, DefaultTargetScope, TechnicalAccessResourceId, Resource?.ToRoleRequest(), RoleRelations?.Select(relation => new TechnicalRoleRelationModel(relation.ContributingTechnicalRoleId)).ToArray(), Operations)
    { Action = Action, AccessRight = AccessRight, AccessMechanismId = AccessMechanismId };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TechnicalRoleContributionDefinition([property: JsonRequired] Guid ContributingTechnicalRoleId);
