using System.Text.Json;
using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

/// <summary>Valida el documento completo; PATCH no fusiona permisos individuales.</summary>
public static class SysMenuPermissionsDocument
{
    public const string ChangeTasks = "access-change-tasks";
    public const string ChangeApproval = "access-change-approve";
    public const int ChangePermissionVersion = 3;
    private static readonly string[] BasicActions = ["view", "create", "edit", "delete"];

    public static bool Equivalent(string before, string after)
    {
        if (before == after) return true;
        if (!IsValid(before) || !IsValid(after)) return false;

        static JsonObject Project(string json)
        {
            var document = JsonNode.Parse(json)!.AsObject();
            document.Remove("updatedAt");
            if (document["permissions"] is JsonArray permissions)
                document["permissions"] = new JsonArray(permissions
                    .OrderBy(row => row!["menuKey"]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase)
                    .Select(row => row!.DeepClone()).ToArray());
            return document;
        }

        return JsonNode.DeepEquals(Project(before), Project(after));
    }

    public static bool IsValid(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!HasOnlyUniqueMembers(root, ["version", "permissions", "updatedAt"])) return false;
            // El objeto vacío conserva el comportamiento predeterminado existente.
            if (!root.EnumerateObject().Any()) return true;
            if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out var number) || number <= 0
                || !root.TryGetProperty("permissions", out var permissions) || permissions.ValueKind != JsonValueKind.Array)
                return false;
            if (root.TryGetProperty("updatedAt", out var updatedAt)
                && (updatedAt.ValueKind != JsonValueKind.String || !updatedAt.TryGetDateTimeOffset(out _))) return false;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var permission in permissions.EnumerateArray())
            {
                if (permission.ValueKind != JsonValueKind.Object
                    || !permission.TryGetProperty("menuKey", out var key) || key.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(key.GetString()) || !keys.Add(key.GetString()!)) return false;
                string[] specific = number < ChangePermissionVersion ? [] : key.GetString()?.ToLowerInvariant() switch
                {
                    ChangeApproval => ["decide"],
                    ChangeTasks => ["dispatch", "retryDispatch", "withdraw"],
                    _ => []
                };
                string[] actions = [.. BasicActions, .. specific];
                if (!HasOnlyUniqueMembers(permission, ["menuKey", .. actions])
                    || actions.Any(action => !IsBoolean(permission, action))) return false;
                if (specific.Length > 0)
                {
                    var baseFlagsToClear = specific[0] == "decide" ? BasicActions : BasicActions.Skip(1);
                    if (baseFlagsToClear.Any(action => IsGranted(permission, action))) return false;
                    if (specific[0] != "decide" && !IsGranted(permission, "view")
                        && specific.Any(action => IsGranted(permission, action))) return false;
                }
            }
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    private static bool IsBoolean(JsonElement permission, string action) =>
        permission.TryGetProperty(action, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False;

    public static bool IsGranted(JsonElement permission, string action) =>
        permission.TryGetProperty(action, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool HasOnlyUniqueMembers(JsonElement value, string[] allowed)
    {
        if (value.ValueKind != JsonValueKind.Object) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(member => allowed.Contains(member.Name, StringComparer.Ordinal) && seen.Add(member.Name));
    }
}
