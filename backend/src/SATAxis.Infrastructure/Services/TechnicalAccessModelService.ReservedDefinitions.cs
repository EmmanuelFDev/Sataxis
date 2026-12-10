using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    // Sólo proyectar el borrador abandonado. No materializar operaciones ni relaciones
    // efectivas hasta que se aplique una nueva propuesta de Crear.
    private async Task<TechnicalRoleModelReadModel> RecoverReservedRoleDefinitionAsync(
        TechnicalRoleModelReadModel current, CancellationToken ct)
    {
        if (current.Status != "Pending" || current.ModelChangeTaskId.HasValue) return current;
        var definition = await ReadReservedDefinitionAsync(nameof(TechnicalRole), current.InternalId,
            ExecutionQueueTypes.RoleModelApplication, current.RowVersion, ct);
        if (definition is null) return current;
        var request = await ResolveRoleRequestAsync(GovernedModelDefinitionJson.Read<TechnicalRoleDefinition>(definition.Value.Json, "No se pudo recuperar la definición del alta del Rol Técnico.").ToRequest(current.RowVersion), ct);
        ValidateRoleDefinition(definition.Value.Snapshot, request);
        var mode = TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode);
        var targetScope = mode == TechnicalRoleMaterializationModes.LogicalContainer
            ? TechnicalRoleOperationTargetScopes.ContentsOnly : TechnicalRoleOperationTargetScopes.Normalize(request.DefaultTargetScope);
        var scope = await ResolveRoleScopeAsync(request, ct);
        var resource = request.ResolvedResource ?? (request.InternalTechnicalAccessResourceId.HasValue
            ? ToResourceModel(await ResolveSelectedTechnicalAccessResourceAsync(request.InternalTechnicalAccessResourceId, scope!, ct), true) : null);
        var relations = ResolveRoleRelations(request);
        var included = await _catalog.GetTechnicalRolesByInternalIdsAsync(
            relations.Select(x => x.InternalContributingTechnicalRoleId).ToArray(), ct);
        var scopes = await ValidateRoleCompositionAsync(current.InternalId, request, ct);
        var destinations = await new TechnicalAccessCatalogService(_db).ReadScopeDestinationsAsync(scopes, ct);
        var connector = request.InternalConnectorId.HasValue ? await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalConnection).ThenInclude(x => x.TechnicalPlatform)
            .SingleAsync(x => x.Id == request.InternalConnectorId && !x.IsDeleted, ct) : null;
        var connectorOperations = connector is null ? [] : await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.ConnectorId == connector.Id && !x.IsDeleted).ToListAsync(ct);
        var operations = (request.Operations ?? []).Select(x => new TechnicalRoleOperation
        {
            OperationType = x.OperationType, ConfigurationSource = x.ConfigurationSource,
            ExecutionMode = x.ExecutionMode, TargetScope = x.TargetScope, CommandTemplate = x.CommandTemplate,
            TimeoutSeconds = x.TimeoutSeconds, MaxRetries = x.MaxRetries, IdempotencyMode = x.IdempotencyMode, Status = x.Status
        }).ToArray();
        return current with
        {
            Code = request.Code, Name = request.Name, Description = Clean(request.Description),
            Criticality = Clean(request.Criticality, "Medium"),
            BusinessApplicationId = request.BusinessApplicationId, ConnectorId = request.ConnectorId,
            InternalBusinessApplicationId = request.InternalBusinessApplicationId, InternalConnectorId = request.InternalConnectorId,
            TechnicalPlatformId = connector?.TechnicalConnection.TechnicalPlatform?.PublicId,
            InternalTechnicalPlatformId = connector?.TechnicalConnection.TechnicalPlatformId,
            AllowedActions = connector is null ? [] : ConnectorOperationConfigurationService.SupportedActions(connector.TechnicalConnection.Type),
            Action = request.Action, AccessRight = request.AccessRight, AccessMechanismId = request.AccessMechanismId,
            MaterializationMode = mode, DefaultTargetScope = targetScope,
            TechnicalAccessResourceId = request.TechnicalAccessResourceId,
            InternalTechnicalAccessResourceId = request.InternalTechnicalAccessResourceId, Resource = resource,
            TechnicalPermissions = await _catalog.GetTechnicalPermissionsByInternalIdsAsync(request.InternalTechnicalPermissionIds, ct),
            IncludedRoles = included,
            RoleRelations = relations.Select(x => x with { Role = included.FirstOrDefault(role => role.Id == x.ContributingTechnicalRoleId) }).ToArray(),
            Operations = connector is null ? [] : ToRoleOperationModels(new TechnicalRole
            { MaterializationMode = mode, DefaultTargetScope = targetScope, AccessMechanismId = request.AccessMechanismId },
                operations, connector, connectorOperations),
            Destinations = destinations.Values.OrderBy(x => x.ApplicationName, StringComparer.Ordinal)
                .ThenBy(x => x.ConnectorName, StringComparer.Ordinal).ThenBy(x => x.ConnectorId).ToArray()
        };
    }

    private async Task<TechnicalPermissionModelReadModel> RecoverReservedPermissionDefinitionAsync(
        TechnicalPermissionModelReadModel current, CancellationToken ct)
    {
        if (current.Status != "Pending" || current.ModelChangeTaskId.HasValue) return current;
        var definition = await ReadReservedDefinitionAsync(nameof(TechnicalPermission), current.InternalId,
            ExecutionQueueTypes.PermissionModelApplication, current.RowVersion, ct);
        if (definition is null) return current;
        var request = await ResolvePermissionRequestAsync(GovernedModelDefinitionJson.Read<TechnicalPermissionDefinition>(definition.Value.Json, "No se pudo recuperar la definición del alta del Permiso Técnico.").ToRequest(current.RowVersion), ct);
        ValidatePermissionDefinition(definition.Value.Snapshot, request);
        var scope = await ResolveTechnicalAccessScopeAsync(request.InternalBusinessApplicationId, request.InternalConnectorId, ct);
        var resource = request.ResolvedResource
            ?? ToResourceModel(await ResolveSelectedTechnicalAccessResourceAsync(request.InternalTechnicalAccessResourceId, scope, ct), true);
        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters().Include(x => x.TechnicalConnection).ThenInclude(x => x.TechnicalPlatform)
            .SingleAsync(x => x.Id == request.InternalConnectorId && !x.IsDeleted, ct);
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.ConnectorId == connector.Id && !x.IsDeleted).ToListAsync(ct);
        var operations = (request.Operations ?? []).Select(x => new TechnicalPermissionOperation
        {
            OperationType = x.OperationType, ExecutionMode = x.ExecutionMode, CommandTemplate = x.CommandTemplate,
            TimeoutSeconds = x.TimeoutSeconds, MaxRetries = x.MaxRetries, IdempotencyMode = x.IdempotencyMode, Status = x.Status
        }).ToArray();
        return current with
        {
            Code = request.Code, Name = request.Name, Description = Clean(request.Description),
            Criticality = Clean(request.Criticality, "Medium"),
            BusinessApplicationId = request.BusinessApplicationId, ConnectorId = request.ConnectorId,
            InternalBusinessApplicationId = request.InternalBusinessApplicationId, InternalConnectorId = request.InternalConnectorId,
            TechnicalPlatformId = (connector.TechnicalConnection.TechnicalPlatform
                ?? throw new InvalidOperationException("No se encontró la Plataforma de la definición reservada.")).PublicId,
            AllowedActions = ConnectorOperationConfigurationService.SupportedActions(connector.TechnicalConnection.Type),
            Action = request.Action, AccessRight = request.AccessRight, AccessMechanismId = request.AccessMechanismId,
            TechnicalAccessResourceId = request.TechnicalAccessResourceId ?? current.TechnicalAccessResourceId,
            InternalTechnicalAccessResourceId = request.InternalTechnicalAccessResourceId ?? current.InternalTechnicalAccessResourceId,
            Resource = resource,
            Operations = ToOperationModels(operations, connector, connectorOperations, request.AccessMechanismId)
        };
    }

    private async Task<(string Json, AccessChangeEntitySnapshot Snapshot)?> ReadReservedDefinitionAsync(
        string entityType, long id, string jobType, string rowVersion, CancellationToken ct)
    {
        // Elegir primero la última propuesta: nunca rescatar otra más antigua si hay una posterior.
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == entityType && x.EntityId == id && x.JobType == jobType)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (task is null || task.OperationType != ExecutionOperationTypes.Create
            || task.Status is not (ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)) return null;
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (!payload.RootElement.TryGetProperty("operationVariant", out var variant)
            || variant.GetString() != ModelProposalVariant) return null;
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(x => x.ExecutionQueueItemId == task.Id && x.EntityType == entityType && x.EntityId == id && !x.IsDeleted, ct);
        if (snapshot.AppliedAt.HasValue) return null;
        if (entityType == nameof(TechnicalRole))
            ValidateProposalIntent<PutTechnicalRoleRequest>(task, snapshot, payload.RootElement, null, true);
        else
            ValidateProposalIntent<PutTechnicalPermissionRequest>(task, snapshot, payload.RootElement, null, false);
        var checkpoint = JsonNode.Parse(snapshot.ApplicationCheckpointJson ?? "null");
        if (checkpoint?["rowVersion"]?.GetValue<string>() != rowVersion
            || checkpoint?["payloadHash"]?.GetValue<string>() != ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(task.PayloadJson)
            || !JsonNode.DeepEquals(JsonNode.Parse(payload.RootElement.GetProperty("afterJson").GetString()!), JsonNode.Parse(snapshot.AfterJson))
            || !JsonNode.DeepEquals(JsonNode.Parse(payload.RootElement.GetProperty("beforeJson").GetString()!), JsonNode.Parse(snapshot.BeforeJson)))
            throw new InvalidOperationException("La reserva del alta técnica no coincide con su evidencia. No se recuperó una definición desactualizada.");
        return (payload.RootElement.GetProperty("modelDefinitionJson").GetString()
            ?? throw new InvalidOperationException("El alta técnica no conserva su definición original."), snapshot);
    }
}
