using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Common;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    private static readonly JsonSerializerOptions ProposalJson = new(JsonSerializerDefaults.Web);

    private static UpdateIntent? ValidateProposalIntent<TPut>(ExecutionQueueItem task,
        AccessChangeEntitySnapshot snapshot, JsonElement payload, string? definitionVersion, bool role)
        where TPut : PutRequest
    {
        if (task.OperationType is not (ExecutionOperationTypes.Create
            or ExecutionOperationTypes.UpdateAttributes
            or ExecutionOperationTypes.ChangeTechnicalComposition
            or ExecutionOperationTypes.Activate
            or ExecutionOperationTypes.Deactivate)
            || !role && task.OperationType == ExecutionOperationTypes.ChangeTechnicalComposition)
            throw new InvalidOperationException("La operación no corresponde a una propuesta de modelo técnico.");
        GovernedModelUpdateIntent.RequireSameJson(payload.GetProperty("beforeJson").GetString(), snapshot.BeforeJson);
        GovernedModelUpdateIntent.RequireSameJson(payload.GetProperty("afterJson").GetString(), snapshot.AfterJson);
        var before = ReadProposalObject(snapshot.BeforeJson);
        var after = ReadProposalObject(snapshot.AfterJson);
        if (after["Id"]?.GetValue<long>() != task.EntityId || after["IsDeleted"]?.GetValue<bool>() != false)
            throw new InvalidOperationException("La fotografía técnica no conserva la identidad de la entidad editable.");
        var fields = PartialUpdateContract<TPut>.EditablePropertyNames(ProposalJson).Where(x => x != "reason").ToArray();
        var snapshotFields = fields.Concat(role
                ? ["Id", "IsDeleted", "TechnicalPlatformId"]
                : new[] { "Id", "IsDeleted", "TechnicalRoleIds" })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (before.Any(x => !snapshotFields.Contains(x.Key)) || after.Any(x => !snapshotFields.Contains(x.Key)))
            throw new InvalidOperationException("La fotografía técnica contiene campos ajenos al modelo de la entidad.");
        var proposed = ProjectProposal(after, fields, role, compareChanges: true);
        if (task.OperationType == ExecutionOperationTypes.Create)
        {
            if (before.Count != 0
                || (payload.TryGetProperty("baseRowVersion", out var version) && version.ValueKind != JsonValueKind.Null)
                || (payload.TryGetProperty("updateIntent", out var intent) && intent.ValueKind != JsonValueKind.Null))
                throw new InvalidOperationException("El alta técnica no conserva un borrador inicial válido.");
            return null;
        }
        if (before["Id"]?.GetValue<long>() != task.EntityId || before["IsDeleted"]?.GetValue<bool>() != false)
            throw new InvalidOperationException("La edición técnica no conserva su estado anterior.");
        if (!role && !JsonNode.DeepEquals(before["TechnicalRoleIds"], after["TechnicalRoleIds"]))
            throw new InvalidOperationException("La propuesta de Permiso Técnico no puede modificar su composición de Roles Técnicos.");
        var metadata = GovernedModelUpdateIntent.RequireMetadata<TPut>(payload);
        if (metadata.Version != definitionVersion)
            throw new InvalidOperationException("La definición técnica no conserva la versión base aprobada.");
        var original = ProjectProposal(before, fields, role, compareChanges: true);
        if (role && JsonNode.DeepEquals(before["BusinessApplicationId"], after["BusinessApplicationId"])
            && JsonNode.DeepEquals(before["ConnectorId"], after["ConnectorId"])
            && !JsonNode.DeepEquals(before["TechnicalPlatformId"], after["TechnicalPlatformId"]))
            throw new InvalidOperationException("La propuesta técnica modifica una Plataforma ajena a su destino aprobado.");
        var changed = fields.Where(field => !JsonNode.DeepEquals(original[field], proposed[field])).ToArray();
        GovernedModelUpdateIntent.RequireChangedProperties(metadata.Intent, changed);
        return metadata.Intent;
    }

    private static JsonObject ReadProposalObject(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("La fotografía técnica debe ser un objeto JSON.");
        var result = new JsonObject(new JsonNodeOptions { PropertyNameCaseInsensitive = true });
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (result.ContainsKey(property.Name))
                throw new InvalidOperationException("La fotografía técnica contiene campos duplicados.");
            result.Add(property.Name, JsonNode.Parse(property.Value.GetRawText()));
        }
        return result;
    }

    private static JsonObject ProjectProposal(JsonObject source, IReadOnlyList<string> fields, bool role, bool compareChanges = false)
    {
        var result = new JsonObject();
        foreach (var field in fields)
        {
            if (!source.TryGetPropertyValue(field, out var value))
                throw new InvalidOperationException("La fotografía técnica no conserva todos los campos del contrato PUT.");
            result[field] = field switch
            {
                "operations" => NormalizeProposalOperations(value, role, source["materializationMode"]?.GetValue<string>()),
                "resource" => compareChanges && source["technicalAccessResourceId"] is JsonValue identity
                    && identity.TryGetValue<long>(out var resourceId) && resourceId > 0
                    ? null : NormalizeProposalResource(value, role),
                _ => value is JsonValue scalar && scalar.TryGetValue<string>(out var text)
                    ? JsonValue.Create(text.Trim()) : value?.DeepClone()
            };
        }
        return result;
    }

    private static JsonNode? NormalizeProposalResource(JsonNode? node, bool role)
    {
        if (node is null) return null;
        var resource = node.Deserialize<TechnicalAccessResourceDefinitionModel>()
            ?? throw new InvalidOperationException("La definición del Recurso Técnico no es válida.");
        return role
            ? JsonSerializer.SerializeToNode(PutTechnicalRoleResourceRequest.From(resource), ProposalJson)!.AsObject()
            : JsonSerializer.SerializeToNode(PutTechnicalPermissionResourceRequest.From(resource), ProposalJson)!.AsObject();
    }

    private static JsonNode NormalizeProposalOperations(JsonNode? node, bool role, string? mode)
    {
        if (node is not JsonArray operations)
            throw new InvalidOperationException("La fotografía técnica no conserva sus operaciones.");
        if (!role)
            return JsonSerializer.SerializeToNode(operations.Select(value => PutTechnicalPermissionOperationRequest.From(
                value?.Deserialize<TechnicalPermissionOperationModel>()
                    ?? throw new InvalidOperationException("La operación del Permiso Técnico no es válida.")))
                .OrderBy(value => value.OperationType, StringComparer.Ordinal), ProposalJson)!;
        if (mode == TechnicalRoleMaterializationModes.LogicalContainer)
        {
            if (operations.Count != 0)
                throw new InvalidOperationException("Un Rol contenedor lógico no admite operaciones físicas propias.");
            return new JsonArray();
        }
        var values = operations.Select(value => value?.Deserialize<TechnicalRoleOperationModel>()
            ?? throw new InvalidOperationException("La operación del Rol Técnico no es válida.")).ToArray();
        return JsonSerializer.SerializeToNode(RequiredPermissionOperationTypes.Select(type =>
            PutTechnicalRoleOperationRequest.From(values.SingleOrDefault(value => value.OperationType == type)
                ?? new TechnicalRoleOperationModel(null, type, "Inherited", null, null, null, null, null, null, "Active")))
            .Where(value => !PutTechnicalRoleOperationRequest.IsInheritedDefault(value))
            .OrderBy(value => value.OperationType, StringComparer.Ordinal), ProposalJson)!;
    }

    private static void ValidateRoleDefinition(AccessChangeEntitySnapshot snapshot, SaveTechnicalRoleModelRequest request)
    {
        var proposed = ReadProposalObject(snapshot.AfterJson);
        var definition = ReadProposalObject(JsonSerializer.Serialize(TechnicalRoleDefinition.From(request)));
        definition["BusinessApplicationId"] = request.InternalBusinessApplicationId;
        definition["ConnectorId"] = request.InternalConnectorId;
        definition["TechnicalAccessResourceId"] = request.ResolvedResource?.InternalId ?? request.InternalTechnicalAccessResourceId;
        definition["TechnicalPermissionIds"] = JsonSerializer.SerializeToNode(request.InternalTechnicalPermissionIds.Order());
        definition["RoleRelations"] = JsonSerializer.SerializeToNode(ResolveRoleRelations(request)
            .Select(x => new { ContributingTechnicalRoleId = x.InternalContributingTechnicalRoleId })
            .OrderBy(x => x.ContributingTechnicalRoleId));
        definition["DefaultTargetScope"] = request.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
            ? TechnicalRoleOperationTargetScopes.ContentsOnly : TechnicalRoleOperationTargetScopes.Normalize(request.DefaultTargetScope);
        SetDefinitionResource(definition, proposed, request.ResolvedResource);
        RequireSameProposal<PutTechnicalRoleRequest>(proposed, definition, true);
    }

    private static void ValidatePermissionDefinition(AccessChangeEntitySnapshot snapshot, SaveTechnicalPermissionModelRequest request)
    {
        var proposed = ReadProposalObject(snapshot.AfterJson);
        var definition = ReadProposalObject(JsonSerializer.Serialize(TechnicalPermissionDefinition.From(request)));
        definition["BusinessApplicationId"] = request.InternalBusinessApplicationId;
        definition["ConnectorId"] = request.InternalConnectorId;
        // La fotografía del Permiso representa con cero un Recurso todavía no persistido.
        definition["TechnicalAccessResourceId"] = request.ResolvedResource?.InternalId ?? request.InternalTechnicalAccessResourceId ?? 0;
        definition["Operations"] = JsonSerializer.SerializeToNode(ResolveOperationRequests(request));
        SetDefinitionResource(definition, proposed, request.ResolvedResource);
        RequireSameProposal<PutTechnicalPermissionRequest>(proposed, definition, false);
    }

    private static void SetDefinitionResource(JsonObject definition, JsonObject proposed, TechnicalAccessResourceDefinitionModel? resource)
    {
        if (resource is not null)
            definition["Resource"]!["InternalId"] = resource.InternalId;
        else if (JsonNode.DeepEquals(definition["TechnicalAccessResourceId"], proposed["TechnicalAccessResourceId"]))
            // Seleccionar un Recurso existente no autoriza modificar su definición.
            definition["Resource"] = proposed["Resource"]?.DeepClone();
    }

    private static void RequireSameProposal<TPut>(JsonObject proposed, JsonObject definition, bool role) where TPut : PutRequest
    {
        var fields = PartialUpdateContract<TPut>.EditablePropertyNames(ProposalJson).Where(x => x != "reason").ToArray();
        if (!JsonNode.DeepEquals(ProjectProposal(proposed, fields, role), ProjectProposal(definition, fields, role)))
            throw new InvalidOperationException("La definición ejecutable no coincide con la fotografía técnica aprobada.");
    }
}
