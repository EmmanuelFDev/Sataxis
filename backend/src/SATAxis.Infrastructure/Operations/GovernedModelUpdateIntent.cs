using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Comprueba metadatos técnicos; cada aplicador conserva su DTO y sus reglas de negocio.</summary>
internal static class GovernedModelUpdateIntent
{
    // La versión del comando se restaura desde su sobre técnico, nunca desde
    // los atributos de la entidad ni desde una versión más reciente del catálogo.
    internal static byte[] ReadVersionForApplication(ExecutionQueueItem task, AccessChangeEntitySnapshot snapshot)
    {
        using var payload = JsonDocument.Parse(task.PayloadJson);
        using var checkpoint = JsonDocument.Parse(snapshot.ApplicationCheckpointJson ?? "{}");
        var version = task.OperationType == ExecutionOperationTypes.Create
            ? ReadString(checkpoint.RootElement, "rowVersion")
            : ReadString(payload.RootElement, "baseRowVersion");
        var bytes = new byte[8];
        if (version is null || !Convert.TryFromBase64String(version, bytes, out var length) || length != bytes.Length)
            throw new InvalidOperationException("El comando no conserva su versión original para aplicar la definición.");
        return bytes;
    }

    internal static string? ReadReason(ExecutionQueueItem task)
    {
        using var payload = JsonDocument.Parse(task.PayloadJson);
        return ReadString(payload.RootElement, "reason");
    }

    public static (string? Version, UpdateIntent? Intent) Require<TPut>(ExecutionQueueItem task,
        AccessChangeEntitySnapshot snapshot, JsonElement payload, params string[] requestOnlyProperties)
        where TPut : PutRequest
        => Require<TPut>(task.OperationType, snapshot.BeforeJson, snapshot.AfterJson, payload, requestOnlyProperties);

    internal static (string? Version, UpdateIntent? Intent) Require<TPut>(ModelChangeRequest request,
        JsonElement payload, params string[] requestOnlyProperties) where TPut : PutRequest
        => Require<TPut>(request.OperationType, request.Snapshot.BeforeJson, request.Snapshot.AfterJson, payload, requestOnlyProperties);

    internal static (string? Version, UpdateIntent? Intent) Require<TPut>(string operationType, string beforeJson,
        string afterJson, JsonElement payload, params string[] requestOnlyProperties) where TPut : PutRequest
    {
        RequireSameJson(ReadString(payload, "beforeJson"), beforeJson);
        RequireSameJson(ReadString(payload, "afterJson"), afterJson);
        var before = ReadObject(beforeJson);
        var after = ReadObject(afterJson);
        // La autoridad sigue siendo el contrato JSON del PUT propio, no una lista paralela de campos de negocio.
        var fields = PartialUpdateContract<TPut>.EditablePropertyNames(new(JsonSerializerDefaults.Web));
        var storedFields = fields.Except(requestOnlyProperties, StringComparer.Ordinal).ToArray();
        if (storedFields.Any(field => !after.ContainsKey(field)))
            throw new InvalidOperationException("La propuesta no conserva todos los campos del modelo aprobado.");
        if (operationType == ExecutionOperationTypes.Create)
        {
            if (before.Count != 0
                || (payload.TryGetProperty("baseRowVersion", out var creationVersion) && creationVersion.ValueKind != JsonValueKind.Null)
                || (payload.TryGetProperty("updateIntent", out var creationIntent) && creationIntent.ValueKind != JsonValueKind.Null))
                throw new InvalidOperationException("La tarea de alta no conserva un borrador inicial válido.");
            return (null, null);
        }
        if (before.Count == 0 || storedFields.Any(field => !before.ContainsKey(field)))
            throw new InvalidOperationException("La edición no conserva el estado anterior completo del modelo.");
        var protectedFields = before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)
            .Except(fields, StringComparer.OrdinalIgnoreCase);
        if (protectedFields.Any(field => !before.ContainsKey(field) || !after.ContainsKey(field)
            || !JsonNode.DeepEquals(before[field], after[field])))
            throw new InvalidOperationException("La propuesta modifica campos que no pertenecen al contrato PUT de la entidad.");
        var metadata = RequireMetadata<TPut>(payload);
        var changed = storedFields.Where(field => !JsonNode.DeepEquals(before[field], after[field])).ToArray();
        RequireChangedProperties(metadata.Intent, changed);
        return metadata;
    }

    public static (string Version, UpdateIntent Intent) RequireMetadata<TPut>(JsonElement payload) where TPut : PutRequest
    {
        var fields = PartialUpdateContract<TPut>.EditablePropertyNames(new(JsonSerializerDefaults.Web));
        var version = ReadString(payload, "baseRowVersion");
        if (version is null || !Convert.TryFromBase64String(version, new byte[8], out var length) || length != 8)
            throw new InvalidOperationException("La edición no conserva una versión base válida.");
        UpdateIntent? intent;
        try
        {
            intent = payload.TryGetProperty("updateIntent", out var value) && value.ValueKind == JsonValueKind.Object
                ? value.Deserialize<UpdateIntent>() : null;
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("La intención de la edición no es válida.", exception);
        }
        if (intent?.RequestedProperties is not { Count: > 0 } requested || intent.ChangedProperties is null
            || requested.Distinct(StringComparer.Ordinal).Count() != requested.Count
            || requested.Except(fields, StringComparer.Ordinal).Any()
            || intent.ChangedProperties.Except(requested, StringComparer.Ordinal).Any())
            throw new InvalidOperationException("La edición no conserva una intención válida para su contrato PUT.");
        return (version, intent);
    }

    public static void RequireChangedProperties(UpdateIntent intent, IReadOnlyList<string> changed)
    {
        if (!changed.SequenceEqual(intent.ChangedProperties, StringComparer.Ordinal))
            throw new InvalidOperationException("Los cambios efectivos del modelo no coinciden con la intención aprobada.");
    }

    public static void RequireSameJson(string? actual, string expected)
    {
        if (string.IsNullOrWhiteSpace(actual) || string.IsNullOrWhiteSpace(expected)
            || ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(actual)
               != ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(expected))
            throw new InvalidOperationException("La definición no coincide con la fotografía aprobada de la tarea.");
    }

    private static string? ReadString(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Dictionary<string, JsonNode?> ReadObject(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject value)
            throw new InvalidOperationException("La fotografía del modelo debe ser un objeto JSON.");
        var result = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in value)
            if (!result.TryAdd(property.Key, property.Value))
                throw new InvalidOperationException("La fotografía del modelo contiene campos duplicados.");
        return result;
    }
}
