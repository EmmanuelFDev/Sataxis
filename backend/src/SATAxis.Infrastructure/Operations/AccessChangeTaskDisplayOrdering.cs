using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessChangeTaskDisplayOrdering
{
    private static readonly StringComparer Comparer = StringComparer.Create(CultureInfo.GetCultureInfo("es"), true);

    public static IEnumerable<AccessChangeTaskDto> Order(IEnumerable<AccessChangeTaskDto> tasks, string field, bool descending)
    {
        if (field.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            var rows = tasks.Select(task => new { Task = task, Label = StatusLabel(task) });
            return (descending
                ? rows.OrderBy(x => string.IsNullOrEmpty(x.Label)).ThenByDescending(x => x.Label, Comparer).ThenBy(x => x.Task.InternalId)
                : rows.OrderBy(x => string.IsNullOrEmpty(x.Label)).ThenBy(x => x.Label, Comparer).ThenBy(x => x.Task.InternalId))
                .Select(x => x.Task);
        }
        var identities = tasks.Select(task => new { Task = task, Payload = Parse(task.PayloadJson) })
            .Select(x => new { x.Task, Title = x.Task.OperationLabel, Entity = Entity(x.Task, x.Payload) });
        return (descending
            ? identities.OrderBy(x => string.IsNullOrEmpty(x.Title)).ThenByDescending(x => x.Title, Comparer)
                .ThenBy(x => string.IsNullOrEmpty(x.Entity)).ThenByDescending(x => x.Entity, Comparer).ThenBy(x => x.Task.InternalId)
            : identities.OrderBy(x => string.IsNullOrEmpty(x.Title)).ThenBy(x => x.Title, Comparer)
                .ThenBy(x => string.IsNullOrEmpty(x.Entity)).ThenBy(x => x.Entity, Comparer).ThenBy(x => x.Task.InternalId))
            .Select(x => x.Task);
    }

    internal static string EntitySortLabel(AccessChangeTaskDto task) => Entity(task, Parse(task.PayloadJson));

    internal static string StatusLabel(AccessChangeTaskDto task)
    {
        if (task.ApplicationStatus is { } application)
            return application switch
            {
                "Accepted" => "Pendiente de aplicación", "Applied" => "Aplicada",
                "Withdrawn" => "Retirada", "Failed" => "Falló la aplicación",
                "PendingReason" => "Pendiente de motivo", "PendingApproval" => "Pendiente de aprobación",
                "Scheduled" => "Programada", "Rejected" => "Rechazada", _ => "Pendiente"
            };
        var result = Parse(task.ResultJson);
        var status = string.IsNullOrWhiteSpace(task.Status) ? "" : task.Status;
        if (status == "Cancelled" && Truthy(Value(result, "extended"))) return "Prorrogada";
        if (status == "Paused")
        {
            if (Truthy(Value(result, "approved"))) return "Aprobada";
            var required = Number(Value(result, "requiredApprovalCount"));
            return required > 0 ? $"Aprobación {Number(Value(result, "approvalCount")).ToString(CultureInfo.InvariantCulture)}/{required.ToString(CultureInfo.InvariantCulture)}" : "Pendiente";
        }
        return status switch
        {
            "Scheduled" => "Programada", "Queued" => "Encolada", "Running" => "En ejecución",
            "Completed" => "Completada", "Cancelled" => "Revertida", "Rejected" => "Rechazada",
            "Failed" => "Fallida", "Retry" => "Reintento", "" => "Pendiente", _ => status
        };
    }

    private static string Entity(AccessChangeTaskDto task, JsonObject payload)
    {
        foreach (var key in new[] { "positionName", "roleName", "sourceName" })
        {
            var name = Text(Value(payload, key));
            if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        return (string.IsNullOrWhiteSpace(task.EntityType) ? "" : task.EntityType) switch
        {
            "Position" => "Posición", "LaborRole" => "Rol Laboral", "SysUser" => "Usuario del sistema",
            "Person" => "Identidad", "TechnicalRole" => "Rol Técnico", "TechnicalPermission" => "Permiso Técnico",
            "" => "Modelo de acceso", _ => task.EntityType
        };
    }

    private static JsonObject Parse(string json)
    {
        try { return JsonNode.Parse(json) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { return new JsonObject(); }
    }

    private static JsonNode? Value(JsonObject obj, string key) => obj[key] ?? obj[char.ToUpperInvariant(key[0]) + key[1..]];
    private static string? Text(JsonNode? value) => value is JsonValue scalar && scalar.TryGetValue<string>(out var text) ? text : value?.ToJsonString();
    private static double Number(JsonNode? value) => double.TryParse(Text(value), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !double.IsNaN(number) ? number : 0;
    private static bool Truthy(JsonNode? value)
    {
        if (value is null) return false;
        if (value is not JsonValue scalar) return true;
        if (scalar.TryGetValue<bool>(out var boolean)) return boolean;
        if (scalar.TryGetValue<string>(out var text)) return text.Length > 0;
        return Number(value) != 0;
    }
}
