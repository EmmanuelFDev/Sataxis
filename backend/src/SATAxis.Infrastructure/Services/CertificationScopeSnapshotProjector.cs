using System.Text.Json;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationScopeSnapshotProjector
{
    internal static string ToPublicJson(
        string? snapshotJson
    )
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return "{}";
        }

        try
        {
            using var document = JsonDocument.Parse(snapshotJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return snapshotJson;
            }

            var properties = document.RootElement.EnumerateObject()
                .Where(property =>
                    !string.Equals(
                        property.Name,
                        "personContexts",
                        StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(
                        property.Name,
                        "personContextsCapturedAt",
                        StringComparison.OrdinalIgnoreCase))
                .ToDictionary(
                    property => property.Name,
                    property => property.Value.Clone(),
                    StringComparer.OrdinalIgnoreCase);

            return JsonSerializer.Serialize(properties);
        }
        catch (JsonException)
        {
            return snapshotJson;
        }
    }
}
