using System.Text.Json;

namespace SATAxis.Infrastructure.Services;

internal static class AccessImpactSnapshotJsonReader
{
    internal static string ReadSnapshotString(
        JsonElement element,
        string name,
        string fallback
    )
    {
        return TryGetSnapshotProperty(element, name, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;
    }

    internal static long ReadSnapshotLong(
        JsonElement element,
        string name,
        long fallback
    )
    {
        if (!TryGetSnapshotProperty(element, name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String
            && long.TryParse(value.GetString(), out number)
                ? number
                : fallback;
    }

    internal static long? ReadSnapshotNullableLong(
        JsonElement element,
        string name
    )
    {
        if (!TryGetSnapshotProperty(element, name, out var value)
            || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var number = ReadSnapshotLong(
            element,
            name,
            0
        );

        return number > 0
            ? number
            : null;
    }

    internal static DateTimeOffset? ReadSnapshotDate(
        JsonElement element,
        string name
    )
    {
        return TryGetSnapshotProperty(element, name, out var value)
            && value.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(value.GetString(), out var parsed)
                ? parsed.ToUniversalTime()
                : null;
    }

    internal static bool ReadSnapshotBoolean(
        JsonElement element,
        string name,
        bool fallback
    )
    {
        if (!TryGetSnapshotProperty(element, name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        return value.ValueKind == JsonValueKind.String
            && bool.TryParse(value.GetString(), out var parsed)
                ? parsed
                : fallback;
    }

    internal static IReadOnlyList<long> ReadSnapshotIds(
        JsonElement element,
        string name
    )
    {
        if (!TryGetSnapshotProperty(element, name, out var values))
        {
            return Array.Empty<long>();
        }

        var result = new HashSet<long>();

        if (values.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in values.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Number
                    && value.TryGetInt64(out var id)
                    && id > 0)
                {
                    result.Add(id);
                }
            }
        }
        else if (values.ValueKind == JsonValueKind.String)
        {
            var parts = (values.GetString() ?? string.Empty).Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            );

            foreach (var part in parts)
            {
                if (long.TryParse(part, out var id)
                    && id > 0)
                {
                    result.Add(id);
                }
            }
        }

        return result
            .OrderBy(x => x)
            .ToArray();
    }

    internal static IReadOnlyList<Guid> ReadSnapshotPublicIds(
        JsonElement element,
        string name
    )
    {
        if (!TryGetSnapshotProperty(element, name, out var values)
            || values.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<Guid>();
        }

        var result = new HashSet<Guid>();

        foreach (var value in values.EnumerateArray())
        {
            if (value.ValueKind == JsonValueKind.String
                && Guid.TryParse(value.GetString(), out var directId))
            {
                result.Add(directId);
                continue;
            }

            if (value.ValueKind != JsonValueKind.Object
                || !TryGetSnapshotProperty(value, "Id", out var id)
                || id.ValueKind != JsonValueKind.String
                || !Guid.TryParse(id.GetString(), out var objectId))
            {
                continue;
            }

            result.Add(objectId);
        }

        return result
            .OrderBy(x => x)
            .ToArray();
    }

    private static bool TryGetSnapshotProperty(
        JsonElement element,
        string name,
        out JsonElement value
    )
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            value = property.Value;
            return true;
        }

        value = default;
        return false;
    }
}
