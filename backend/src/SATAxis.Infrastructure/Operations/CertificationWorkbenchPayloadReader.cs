using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchPayloadReader
{
    internal static string? StringProp(
        JsonElement root,
        string name
    )
    {
        return root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(
                name,
                out var prop
            )
            && prop.ValueKind != JsonValueKind.Null
                ? prop.ToString()
                : null;
    }

    internal static DateTimeOffset? DateProp(
        JsonElement root,
        string name,
        TimeZoneInfo systemTimeZone
    )
    {
        var raw = StringProp(
            root,
            name
        )?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var timeSeparator = raw.IndexOf('T');
        var offsetSeparator = timeSeparator >= 0
            ? raw.LastIndexOfAny([
                '+',
                '-'
            ])
            : -1;
        var hasExplicitOffset = raw.EndsWith(
                "Z",
                StringComparison.OrdinalIgnoreCase
            )
            || offsetSeparator > timeSeparator;
        if (hasExplicitOffset
            && DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var offsetValue
            ))
        {
            return offsetValue.ToUniversalTime();
        }

        if (!DateTime.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces,
            out var localValue
        ))
        {
            return null;
        }

        return SystemTimeZoneConversion.ResolveLocal(
            localValue,
            systemTimeZone
        ).OccursAtUtc;
    }

    internal static int? IntProp(
        JsonElement root,
        string name
    )
    {
        return root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(
                name,
                out var value
            )
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var parsed)
                ? parsed
                : null;
    }

    internal static Guid? GuidProp(
        JsonElement root,
        string name
    )
    {
        return Guid.TryParse(
            StringProp(
                root,
                name
            ),
            out var value
        )
            ? value
            : null;
    }

    internal static bool BoolProp(
        JsonElement root,
        string name,
        bool fallback
    )
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(
                name,
                out var prop
            ))
        {
            return fallback;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(
                prop.GetString(),
                out var value
            ) => value,
            _ => fallback
        };
    }

    internal static List<Guid> GuidArrayProp(
        JsonElement root,
        string name
    )
    {
        var result = new List<Guid>();
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(
                name,
                out var prop
            )
            || prop.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String
                && Guid.TryParse(
                    item.GetString(),
                    out var id
                )
                && id != Guid.Empty)
            {
                result.Add(id);
            }
        }

        return result
            .Distinct()
            .ToList();
    }
}
