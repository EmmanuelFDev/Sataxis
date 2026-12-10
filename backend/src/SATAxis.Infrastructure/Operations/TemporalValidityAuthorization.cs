using System.Globalization;
using System.Text.Json;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Lee las fechas de la definición de modelo aprobada para conservar su agenda.</summary>
internal static class TemporalValidityAuthorization
{
    internal static bool TryStart(string json, out DateTimeOffset? start)
        => TryDate(json, ["ValidFrom", "StartDate"], out start);

    internal static bool TryEnd(string json, out DateTimeOffset? end)
        => TryDate(json, ["ValidTo", "EndDate", "ExpiresAt"], out end);

    private static bool TryDate(string json, string[] names, out DateTimeOffset? end)
    {
        end = null;
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!names.Contains(property.Name, StringComparer.OrdinalIgnoreCase)) continue;
            if (property.Value.ValueKind == JsonValueKind.Null) return true;
            if (!DateTimeOffset.TryParse(property.Value.ToString(), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var value))
                throw new InvalidOperationException("La autorización temporal no contiene una fecha válida.");
            end = value;
            return true;
        }
        return false;
    }
}
