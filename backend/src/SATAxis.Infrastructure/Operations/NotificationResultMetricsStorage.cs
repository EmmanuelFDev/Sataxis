using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Notifications;

namespace SATAxis.Infrastructure.Operations;

internal static class NotificationResultMetricsStorage
{
    internal static string? Capture(string? context, IReadOnlyList<NotificationMetricGroupDto>? metrics,
        IReadOnlyList<NotificationAccessResolutionDto>? resolutions = null, string? details = null)
    {
        if (metrics is not { Count: > 0 } && resolutions is not { Count: > 0 } && string.IsNullOrWhiteSpace(details)) return context;
        JsonObject? root;
        try { root = string.IsNullOrWhiteSpace(context) ? new JsonObject { ["Version"] = 1 } : JsonNode.Parse(context) as JsonObject; }
        catch (JsonException) { return context; }
        if (root is null) return context;
        if (metrics is { Count: > 0 }) root["ResultMetrics"] = JsonSerializer.SerializeToNode(metrics);
        if (resolutions is { Count: > 0 }) root["ResultResolutions"] = JsonSerializer.SerializeToNode(resolutions);
        if (!string.IsNullOrWhiteSpace(details)) root["ResultDetails"] = details;
        return root.ToJsonString();
    }

    internal static IReadOnlyList<NotificationAccessResolutionDto> ReadResolutions(string? context)
    {
        try
        {
            using var doc = JsonDocument.Parse(context ?? "{}");
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("ResultResolutions", out var value)
                || value.ValueKind != JsonValueKind.Array) return [];
            return (value.Deserialize<NotificationAccessResolutionDto[]>() ?? [])
                .Where(item => item is not null && item.TaskId != Guid.Empty && !string.IsNullOrWhiteSpace(item.Description)).ToArray();
        }
        catch (JsonException) { return []; }
    }

    internal static string? ReadDetails(string? context)
    {
        try
        {
            using var doc = JsonDocument.Parse(context ?? "{}");
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("ResultDetails", out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    internal static IReadOnlyList<NotificationMetricGroupDto> Read(string? context)
    {
        if (string.IsNullOrWhiteSpace(context)) return [];
        try
        {
            using var doc = JsonDocument.Parse(context);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("ResultMetrics", out var value)
                || value.ValueKind != JsonValueKind.Array) return [];
            var metrics = value.Deserialize<NotificationMetricGroupDto[]>() ?? [];
            return metrics.Where(metric => metric is not null && metric.Total >= 0 && !string.IsNullOrWhiteSpace(metric.Label)).ToArray();
        }
        catch (JsonException) { return []; }
    }
}
