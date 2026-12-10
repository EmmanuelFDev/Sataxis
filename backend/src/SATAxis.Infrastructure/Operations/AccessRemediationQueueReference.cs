using System.Globalization;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessRemediationQueueReference
{
    private static readonly string[] TaskIdKeys = ["accessRemediationTaskId", "remediationTaskId", "taskId"];

    public static long ResolveTaskId(string entityType, long? entityId, string payloadJson)
    {
        if (entityId is > 0 && entityType.Equals(nameof(AccessRemediationTask), StringComparison.OrdinalIgnoreCase))
            return entityId.Value;

        if (string.IsNullOrWhiteSpace(payloadJson))
            return 0;

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return 0;

            var properties = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in document.RootElement.EnumerateObject())
                properties[property.Name] = property.Value;

            foreach (var key in TaskIdKeys)
            {
                if (properties.TryGetValue(key, out var value)
                    && (value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                    && long.TryParse(value.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var taskId)
                    && taskId > 0)
                    return taskId;
            }
        }
        catch (JsonException)
        {
            // Un payload histórico inválido no permite establecer el vínculo.
        }

        return 0;
    }
}
