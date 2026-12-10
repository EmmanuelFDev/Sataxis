using System.Text.Json;
using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

public sealed record PolicyAccessReconciliationCheckpoint(
    string EntityType,
    long EntityId,
    IReadOnlyDictionary<long, PolicyAccessReconciliationScope> PersonScopes,
    int Version = 1,
    PolicyAccessReconciliationScope? PopulationScope = null,
    bool PopulationResolved = true)
{
    public const string ResultProperty = "policyAccessReconciliationCheckpoint";

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyCollection<long>? IndependentFormalPermissionIds { get; init; }

    public static PolicyAccessReconciliationCheckpoint? Read(string? resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson)) return null;
        try
        {
            var root = JsonNode.Parse(resultJson) as JsonObject
                ?? throw new JsonException("El resultado de la tarea no es un objeto válido.");
            if (!root.TryGetPropertyValue(ResultProperty, out var node)) return null;
            if (node is null) throw new JsonException("El checkpoint de alcance es nulo.");
            var checkpoint = node.Deserialize<PolicyAccessReconciliationCheckpoint>();
            if (checkpoint is null || checkpoint.Version != 1 || checkpoint.EntityId <= 0
                || string.IsNullOrWhiteSpace(checkpoint.EntityType) || checkpoint.PersonScopes is null
                || checkpoint.PersonScopes.Any(x => x.Key <= 0 || InvalidScope(x.Value))
                || checkpoint.IndependentFormalPermissionIds?.Any(id => id <= 0) == true
                || !checkpoint.PopulationResolved && (checkpoint.EntityType is not ("LaborRole" or "Position" or "OrganizationUnitPosition"
                    or "PositionLaborRole" or "OrganizationUnitPositionLaborRole" or "OrganizationUnit") || checkpoint.PopulationScope is null)
                || checkpoint.PopulationScope is not null && InvalidScope(checkpoint.PopulationScope))
                throw new JsonException("El checkpoint de alcance no es válido.");
            return checkpoint;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("No se pudo recuperar el alcance de reconciliación de la tarea.", ex);
        }
    }

    private static bool InvalidScope(PolicyAccessReconciliationScope? scope)
        => scope is null || scope.RequestedTechnicalRoleIds is null || scope.TechnicalRoleIds is null
            || scope.TechnicalPermissionIds is null
            || scope.RequestedTechnicalRoleIds.Any(id => id <= 0)
            || scope.TechnicalRoleIds.Any(id => id <= 0)
            || scope.TechnicalPermissionIds.Any(id => id <= 0)
            || scope.AccountIds?.Any(id => id <= 0) == true
            || scope.RemovedRequestedTechnicalRoleIds?.Any(id => id <= 0) == true
            || scope.RemovedTechnicalRoleIds?.Any(id => id <= 0 || !scope.TechnicalRoleIds.Contains(id)) == true
            || scope.RemovedTechnicalPermissionIds?.Any(id => id <= 0 || !scope.TechnicalPermissionIds.Contains(id)) == true
            || scope.GrantTechnicalRoleIds?.Any(id => id <= 0 || !scope.TechnicalRoleIds.Contains(id)) == true
            || scope.GrantTechnicalPermissionIds?.Any(id => id <= 0 || !scope.TechnicalPermissionIds.Contains(id)) == true;

    public string Write(string? resultJson)
    {
        var root = string.IsNullOrWhiteSpace(resultJson) ? new JsonObject()
            : JsonNode.Parse(resultJson) as JsonObject
              ?? throw new InvalidOperationException("El resultado de la tarea no es un objeto válido.");
        root[ResultProperty] = JsonSerializer.SerializeToNode(this);
        return root.ToJsonString();
    }
}
