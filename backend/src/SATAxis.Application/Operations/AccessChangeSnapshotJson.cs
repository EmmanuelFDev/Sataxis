using System.Text.Json;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Positions;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Application.Operations;

public static class AccessChangeSnapshotJson
{
    public static string Serialize(
        LaborRoleModelReadModel? model,
        bool isDeleted = false
    )
    {
        return model is null ? "{}" : JsonSerializer.Serialize(new { model.Id, model.Code, model.Name, model.Description, model.Criticality, model.Status, TechnicalRoleIds = model.TechnicalRoles.Select(x => x.Id).OrderBy(x => x).ToArray(), TechnicalPermissionIds = model.TechnicalPermissions.Select(x => x.Id).OrderBy(x => x).ToArray(), IsDeleted = isDeleted });
    }

    public static string Serialize(
        PositionLaborRoleModelReadModel? model,
        bool isDeleted = false
    )
    {
        return model is null ? "{}" : JsonSerializer.Serialize(new { model.Id, model.Code, model.Name, model.Description, model.Criticality, model.Status, model.ResponsiblePersonId, LaborRoleIds = model.LaborRoles.Select(x => x.Id).OrderBy(x => x).ToArray(), IsDeleted = isDeleted });
    }

    public static string Serialize(
        PositionLaborRoleModelSnapshot? model,
        bool isDeleted = false
    )
    {
        return model is null ? "{}" : JsonSerializer.Serialize(new { model.Id, model.Code, model.Name, model.Description, model.Criticality, model.Status, model.ResponsiblePersonId, LaborRoleIds = model.LaborRoleIds.OrderBy(x => x).ToArray(), IsDeleted = isDeleted });
    }

    public static string Serialize(
        TechnicalRoleModelReadModel? model,
        bool isDeleted = false
    )
    {
        return model is null ? "{}" : JsonSerializer.Serialize(new { Id = model.InternalId, model.Code, model.Name, model.AccessMechanismId, model.Action, model.AccessRight, TechnicalPlatformId = model.InternalTechnicalPlatformId, BusinessApplicationId = model.InternalBusinessApplicationId, ConnectorId = model.InternalConnectorId, TechnicalAccessResourceId = model.InternalTechnicalAccessResourceId, model.Description, model.Criticality, model.Status, model.MaterializationMode, model.DefaultTargetScope, TechnicalPermissionIds = model.TechnicalPermissions.Select(x => x.InternalId).OrderBy(x => x).ToArray(), RoleRelations = (model.RoleRelations ?? Array.Empty<TechnicalRoleRelationModel>()).Select(x => new { ContributingTechnicalRoleId = x.InternalContributingTechnicalRoleId }).OrderBy(x => x.ContributingTechnicalRoleId).ToArray(), Resource = ToSnapshot(model.Resource), Operations = (model.Operations ?? Array.Empty<TechnicalRoleOperationModel>()).Select(x => new { x.InternalId, x.OperationType, x.ConfigurationSource, x.ExecutionMode, x.TargetScope, x.CommandTemplate, x.TimeoutSeconds, x.MaxRetries, x.IdempotencyMode, x.Status }).OrderBy(x => x.OperationType, StringComparer.Ordinal).ThenBy(x => x.InternalId).ToArray(), IsDeleted = isDeleted });
    }

    public static string Serialize(
        TechnicalPermissionModelReadModel? model,
        bool isDeleted = false
    )
    {
        return model is null ? "{}" : JsonSerializer.Serialize(new { Id = model.InternalId, model.Code, model.Name, model.AccessMechanismId, BusinessApplicationId = model.InternalBusinessApplicationId, ConnectorId = model.InternalConnectorId, TechnicalAccessResourceId = model.InternalTechnicalAccessResourceId, model.Action, model.AccessRight, model.Description, model.Criticality, model.Status, TechnicalRoleIds = model.TechnicalRoleIds.OrderBy(x => x).ToArray(), Resource = ToSnapshot(model.Resource), Operations = model.Operations.Select(x => new { x.InternalId, x.OperationType, x.ExecutionMode, x.CommandTemplate, x.TimeoutSeconds, x.MaxRetries, x.IdempotencyMode, x.Status }).OrderBy(x => x.OperationType, StringComparer.Ordinal).ThenBy(x => x.InternalId).ToArray(), IsDeleted = isDeleted });
    }

    private static object? ToSnapshot(
        TechnicalAccessResourceDefinitionModel? resource
    )
    {
        return resource is null ? null : new
        {
            InternalId = resource.InternalId,
            resource.Code,
            resource.ResourceType,
            resource.ExternalReference,
            resource.ExternalReferenceType,
            resource.ExternalScope,
            resource.Shared,
            resource.ResourcePath
        };
    }
}
