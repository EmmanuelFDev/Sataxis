using System.Text.Json;
using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationHierarchySnapshotReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    internal static IReadOnlyList<CertificationHierarchyTechnicalApplication> ReadTechnicalApplications(
        string scopeSnapshotJson
    )
    {
        if (string.IsNullOrWhiteSpace(scopeSnapshotJson))
        {
            return Array.Empty<CertificationHierarchyTechnicalApplication>();
        }

        try
        {
            using var document = JsonDocument.Parse(scopeSnapshotJson);
            var property = document.RootElement.ValueKind == JsonValueKind.Object
                ? document.RootElement.EnumerateObject().FirstOrDefault(candidate =>
                    candidate.Name.Equals(
                        "technicalScopeApplications",
                        StringComparison.OrdinalIgnoreCase))
                : default;

            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<CertificationHierarchyTechnicalApplication>();
            }

            return JsonSerializer.Deserialize<List<CertificationHierarchyTechnicalApplication>>(
                       property.Value.GetRawText(),
                       JsonOptions)
                   ?? new List<CertificationHierarchyTechnicalApplication>();
        }
        catch (JsonException)
        {
            return Array.Empty<CertificationHierarchyTechnicalApplication>();
        }
    }
}
