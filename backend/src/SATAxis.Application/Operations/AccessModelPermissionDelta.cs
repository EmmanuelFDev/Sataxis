using System.Text.Json;

namespace SATAxis.Application.Operations;

public static class AccessModelPermissionDelta
{
    public static IReadOnlyCollection<Guid> ReadRemovedRoles(string beforeJson, string afterJson)
    {
        var (beforeIds, afterIds) = ReadSnapshots(beforeJson, afterJson, "TechnicalRoleIds");
        return beforeIds.Except(afterIds).Order().ToArray();
    }

    public static IReadOnlyCollection<Guid> ReadAffectedRoles(string beforeJson, string afterJson)
    {
        var (beforeIds, afterIds) = ReadSnapshots(beforeJson, afterJson, "TechnicalRoleIds");
        return beforeIds.Except(afterIds).Union(afterIds.Except(beforeIds)).Order().ToArray();
    }

    public static IReadOnlyCollection<Guid> ReadRemovedPermissions(string beforeJson, string afterJson)
    {
        var (beforeIds, afterIds) = ReadSnapshots(beforeJson, afterJson);
        return beforeIds.Except(afterIds).OrderBy(x => x).ToArray();
    }

    public static IReadOnlyCollection<Guid> ReadAffectedPermissions(string beforeJson, string afterJson)
    {
        var (beforeIds, afterIds) = ReadSnapshots(beforeJson, afterJson);
        return beforeIds.Except(afterIds)
            .Concat(afterIds.Except(beforeIds))
            .OrderBy(x => x)
            .ToArray();
    }

    private static (IReadOnlyCollection<Guid> Before, IReadOnlyCollection<Guid> After) ReadSnapshots(
        string beforeJson,
        string afterJson,
        string collectionName = "TechnicalPermissionIds")
    {
        try
        {
            using var before = JsonDocument.Parse(beforeJson);
            using var after = JsonDocument.Parse(afterJson);
            return (ReadIds(before.RootElement, collectionName), ReadIds(after.RootElement, collectionName));
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(collectionName == "TechnicalRoleIds"
                ? "El cambio de composición no contiene identificadores de Roles Técnicos válidos."
                : "El cambio de composición no contiene identificadores de Permisos Técnicos válidos.", ex);
        }
    }

    private static IReadOnlyCollection<Guid> ReadIds(JsonElement snapshot, string collectionName)
    {
        if (snapshot.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("La composición debe ser un objeto.");
        }
        foreach (var property in snapshot.EnumerateObject())
        {
            if (!property.Name.Equals(collectionName, StringComparison.OrdinalIgnoreCase)) continue;
            if (property.Value.ValueKind != JsonValueKind.Array) throw new JsonException("La composición debe contener una lista de identificadores técnicos.");
            var ids = new HashSet<Guid>();
            foreach (var value in property.Value.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var id) || id == Guid.Empty)
                    throw new JsonException("El identificador técnico no es válido.");
                ids.Add(id);
            }
            return ids;
        }
        return [];
    }
}
