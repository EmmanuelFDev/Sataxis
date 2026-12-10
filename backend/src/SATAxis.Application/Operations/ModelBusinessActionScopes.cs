using System.Text.Json;
using SATAxis.Application.Agile;

namespace SATAxis.Application.Operations;

/// <summary>Relaciona comandos de almacenamiento existentes con su autoridad pública de negocio.</summary>
public static class ModelBusinessActionScopes
{
    public static ModelChangePolicyScope Resolve(ModelChangePolicyScope scope, string? variant = null, string? structureType = null)
    {
        var (entity, operation) = (scope.EntityType, scope.OperationType);
        ModelChangePolicyScope mapped = entity switch
        {
            "PositionLaborRole" when operation is "Create" or "Activate" => new("Position", "AddLaborRole"),
            "PositionLaborRole" when operation is "Delete" or "Deactivate" => new("Position", "RemoveLaborRole"),
            "OrganizationUnitPosition" when operation == "Create" => new("OrganizationUnit", "AddPosition"),
            "OrganizationUnitPosition" when operation == "Delete" => new("OrganizationUnit", "RemovePosition"),
            "OrganizationUnitPositionLaborRole" when operation == "Create" => new("OrganizationUnit", "AddContextualLaborRole"),
            "OrganizationUnitPositionLaborRole" when operation == "Delete" => new("OrganizationUnit", "RemoveContextualLaborRole"),
            "PersonAdditionalLaborRoleAssignment" when operation == "AssignRelation" => new("Person", "AddAdditionalLaborRole"),
            "PersonAdditionalLaborRoleAssignment" when operation == "Delete" => new("Person", "RemoveAdditionalLaborRole"),
            "PersonOrganizationalAssignment" when operation == "AssignRelation" => new("Person", "AssignOrganizationalPosition"),
            "PersonOrganizationalAssignment" when operation == "Move" => new("Person", "MoveOrganizationalPosition"),
            "PersonOrganizationalAssignment" when operation == "Delete" => new("Person", "RemoveOrganizationalAssignment"),
            "PersonOrganizationalAssignment" when operation == "UpdateAttributes" && variant == "PersonOrganizationalAssignmentPrimary"
                => new("Person", "UpdatePrimaryOrganizationalPosition"),
            "PersonOrganizationalAssignment" when operation == "UpdateAttributes" && variant == "CompensateMovement"
                => new("Person", "MoveOrganizationalPosition"),
            "PersonOrganizationalAssignment" when operation == "UpdateAttributes"
                && variant is "CancelMovement" or "CancelScheduledReturn" or "CancelScheduledClosure"
                => new("Person", "CancelOrganizationalSchedule"),
            "BusinessApplicationConnector" when operation is "AssignRelation" or "Delete" => new("BusinessApplication", "UpdateConnectors"),
            "BusinessApplicationConnector" when operation == "UpdateAttributes" => new("BusinessApplication", "UpdateExternalIdentifier"),
            "AgileStructureRoleConfiguration" => new("AgileRole", operation switch
            {
                "AssignRelation" => "AssignStructureRole", "RemoveRelation" => "RemoveStructureRole",
                "Activate" => "ActivateStructureRole", "Deactivate" => "DeactivateStructureRole",
                "UpdateAttributes" => "UpdateStructureRoleValidity", _ => operation
            }),
            "PersonAgileRoleAssignment" when structureType is "Tribe" or "Squad" or "Chapter" or "Guild" => new("Person",
                (operation == "AssignRelation" ? "AssignAgileRoleIn"
                    : operation == "RemoveRelation" || variant is "AgileAssignmentClose" or "AgileAssignmentCancelFuture" ? "RemoveAgileAssignmentIn"
                    : operation is "UpdateAttributes" or "ExtendValidity" ? "ExtendAgileAssignmentIn"
                    : throw new InvalidOperationException("La operación de asignación Agile no tiene una autoridad de negocio definida.")) + structureType),
            _ => scope
        };
        return ModelBusinessActionCatalog.Find(mapped.EntityType, mapped.OperationType) is null ? mapped
            : ModelBusinessActionCatalog.CanonicalScope(mapped.EntityType, mapped.OperationType);
    }

    public static IReadOnlyList<ModelChangePolicyScope> Resolve(IReadOnlyList<ModelChangePolicyScope> scopes, JsonElement payload)
    {
        var variant = payload.TryGetProperty("operationVariant", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var structureType = scopes.Any(x => x.EntityType == "PersonAgileRoleAssignment")
            ? ReadStructureType(payload, "afterJson") ?? ReadStructureType(payload, "beforeJson") : null;
        var result = new List<ModelChangePolicyScope>();
        foreach (var scope in scopes)
        {
            // El ancla técnica del editor del conjunto no es una tercera intención de negocio.
            if (scope.EntityType == "OrganizationUnitPosition" && scope.OperationType == "UpdateAttributes"
                && scopes.Any(x => x.EntityType == "OrganizationUnitPositionLaborRole" && x.OperationType is "Create" or "Delete")) continue;
            if (scope.EntityType == "PositionLaborRole" && scope.OperationType == "UpdateAttributes")
            {
                var before = ReadPositionRole(payload, "beforeJson");
                var after = ReadPositionRole(payload, "afterJson");
                var changedEndpoints = before.PositionId != after.PositionId || before.LaborRoleId != after.LaborRoleId;
                if (changedEndpoints || IsActive(before.Status) && !IsActive(after.Status)) result.Add(new("Position", "RemoveLaborRole"));
                if (changedEndpoints || !IsActive(before.Status) && IsActive(after.Status)) result.Add(new("Position", "AddLaborRole"));
                continue;
            }
            if (scope.EntityType == "PersonAgileRoleAssignment" && scope.OperationType == "UpdateAttributes"
                && variant == AgileAssignmentPlanOperations.EditValidity)
            {
                var before = ReadAssignmentPeriod(payload, "beforeJson");
                var after = ReadAssignmentPeriod(payload, "afterJson");
                if (!after.Covers(before)) result.Add(Resolve(scope, AgileAssignmentPlanOperations.Close, structureType));
                if (before == after || !before.Covers(after)) result.Add(Resolve(scope, AgileAssignmentPlanOperations.ExtendValidity, structureType));
                continue;
            }
            result.Add(Resolve(scope, variant, structureType));
        }
        if (result.Count == 0) throw new InvalidOperationException("El comando no contiene una intención de negocio gobernable.");
        if (result.Any(x => ModelBusinessActionCatalog.Find(x.EntityType, x.OperationType) is null))
            throw new InvalidOperationException("El comando contiene una operación sin una política de negocio definida.");
        return result.DistinctBy(x => x.Key).ToArray();
    }

    private static PositionRoleScope ReadPositionRole(JsonElement payload, string property) =>
        JsonSerializer.Deserialize<PositionRoleScope>(payload.GetProperty(property).GetString()!, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        ?? throw new InvalidOperationException("La propuesta no conserva el vínculo de Posición y Rol Laboral.");

    private static bool IsActive(string status) => status.Equals("Active", StringComparison.OrdinalIgnoreCase)
        || status.Equals("Activo", StringComparison.OrdinalIgnoreCase);

    private static string? ReadStructureType(JsonElement payload, string property)
    {
        if (!payload.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString())) return null;
        return JsonSerializer.Deserialize<AssignmentScope>(value.GetString()!, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })?.StructureType;
    }

    private static AgileValidityPeriod ReadAssignmentPeriod(JsonElement payload, string property)
    {
        using var snapshot = JsonDocument.Parse(payload.GetProperty(property).GetString()!);
        DateTimeOffset? ReadDate(string name)
        {
            var date = snapshot.RootElement.GetProperty(name);
            return date.ValueKind == JsonValueKind.Null ? null : date.GetDateTimeOffset();
        }
        return new(ReadDate("ValidFrom"), ReadDate("ValidTo"));
    }

    private sealed record AssignmentScope(string? StructureType);
    private sealed record PositionRoleScope(long PositionId, long LaborRoleId, string Status);
}
