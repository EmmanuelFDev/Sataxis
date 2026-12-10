using System.Text.Json;

namespace SATAxis.Application.Operations;

/// <summary>Lee exclusivamente los snapshots internos persistidos de configuración Agile.</summary>
public static class AgileConfigurationAccessDelta
{
    public static PolicyAccessReconciliationScope Read(string beforeJson, string afterJson)
    {
        try
        {
            using var beforeDocument = JsonDocument.Parse(beforeJson);
            using var afterDocument = JsonDocument.Parse(afterJson);
            var before = beforeDocument.RootElement;
            var after = afterDocument.RootElement;
            if (before.ValueKind != JsonValueKind.Object || after.ValueKind != JsonValueKind.Object)
                throw new JsonException("Los snapshots deben ser objetos.");
            var beforeRoles = IsRetired(before) ? [] : ReadIds(before, "TechnicalRoleIds");
            var afterRoles = IsRetired(after) ? [] : ReadIds(after, "TechnicalRoleIds");
            var beforePermissions = IsRetired(before) ? [] : ReadIds(before, "TechnicalPermissionIds");
            var afterPermissions = IsRetired(after) ? [] : ReadIds(after, "TechnicalPermissionIds");
            var validityChanged = !Equals(Value(before, "ValidFrom"), Value(after, "ValidFrom"))
                                  || !Equals(Value(before, "ValidTo"), Value(after, "ValidTo"));
            var affectedRoles = validityChanged ? beforeRoles.Union(afterRoles) : beforeRoles.Except(afterRoles).Union(afterRoles.Except(beforeRoles));
            var affectedPermissions = validityChanged ? beforePermissions.Union(afterPermissions) : beforePermissions.Except(afterPermissions).Union(afterPermissions.Except(beforePermissions));
            return new(affectedRoles.Order().ToArray(), [], affectedPermissions.Order().ToArray(),
                RemovedRequestedTechnicalRoleIds: (validityChanged ? beforeRoles : beforeRoles.Except(afterRoles)).Order().ToArray(),
                RemovedTechnicalPermissionIds: (validityChanged ? beforePermissions : beforePermissions.Except(afterPermissions)).Order().ToArray());
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("El cambio de configuración Agile no contiene un alcance técnico válido.", ex);
        }
    }

    private static bool IsRetired(JsonElement snapshot) =>
        Value(snapshot, "IsDeleted")?.Equals("true", StringComparison.OrdinalIgnoreCase) == true
        || new[] { "Retirado", "Eliminado", "Inactive", "Inactivo" }
            .Contains(Value(snapshot, "Status"), StringComparer.OrdinalIgnoreCase);

    private static string? Value(JsonElement snapshot, string name)
    {
        foreach (var property in snapshot.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString();
        return null;
    }

    private static long[] ReadIds(JsonElement snapshot, string name)
    {
        foreach (var property in snapshot.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (property.Value.ValueKind != JsonValueKind.Array) throw new JsonException("El alcance debe contener una lista.");
            var result = new HashSet<long>();
            foreach (var item in property.Value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt64(out var id) || id <= 0)
                    throw new JsonException("El alcance interno contiene un identificador inválido.");
                result.Add(id);
            }
            return result.Order().ToArray();
        }
        return [];
    }
}
