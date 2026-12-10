using System.Text.Json;
using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

/// <summary>
/// Conserva la población autorizada antes de validar una activación con SoD.
/// Los destinos físicos continúan bajo la autoridad del checkpoint de reconciliación.
/// </summary>
public sealed record PolicyActivationPopulationCheckpoint(
    string EntityType,
    long EntityId,
    IReadOnlyCollection<long> PersonIds,
    int Version = 1)
{
    public const string ResultProperty = "policyActivationPopulationCheckpoint";

    public static PolicyActivationPopulationCheckpoint? Read(string? resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson)) return null;
        try
        {
            var root = JsonNode.Parse(resultJson) as JsonObject
                ?? throw new JsonException("El resultado de la tarea no es un objeto válido.");
            if (!root.TryGetPropertyValue(ResultProperty, out var node)) return null;
            if (node is null) throw new JsonException("El checkpoint de población de activación es nulo.");
            var checkpoint = node.Deserialize<PolicyActivationPopulationCheckpoint>();
            if (checkpoint is null || checkpoint.Version != 1 || checkpoint.EntityId <= 0
                || string.IsNullOrWhiteSpace(checkpoint.EntityType) || checkpoint.PersonIds is null
                || checkpoint.PersonIds.Any(id => id <= 0)
                || checkpoint.PersonIds.Count != checkpoint.PersonIds.Distinct().Count())
                throw new JsonException("El checkpoint de población de activación no es válido.");
            return checkpoint;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                "No se pudo recuperar la población autorizada de la activación.", ex);
        }
    }

    public string Write(string? resultJson)
    {
        var root = string.IsNullOrWhiteSpace(resultJson) ? new JsonObject()
            : JsonNode.Parse(resultJson) as JsonObject
              ?? throw new InvalidOperationException("El resultado de la tarea no es un objeto válido.");
        root[ResultProperty] = JsonSerializer.SerializeToNode(this with
        {
            PersonIds = PersonIds.Distinct().Order().ToArray()
        });
        return root.ToJsonString();
    }
}
