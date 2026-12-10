using System.Text.Json;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

public sealed class QueuePayload
{
    private readonly JsonElement _root;
    public string Raw { get; }

    private QueuePayload(
        string raw,
        JsonElement root
    )
    {
        Raw = raw;
        _root = root.Clone();
    }

    public static QueuePayload Parse(
        string json
    )
    {
        var raw = string.IsNullOrWhiteSpace(json) ? "{}" : json;
        using var document = JsonDocument.Parse(raw);
        return new QueuePayload(raw, document.RootElement);
    }

    public long GetLong(
        string name
    )
    {
        if (!_root.TryGetProperty(name, out var value))
        {
            return 0;
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        {
            return number;
        }
        return long.TryParse(value.ToString(), out var parsed) ? parsed : 0;
    }

    public IReadOnlyList<long> GetLongArray(
        string name
    )
    {
        if (!_root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<long>();
        }
        var result = new HashSet<long>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var number) && number > 0)
            {
                result.Add(number);
            }
            else if (long.TryParse(item.ToString(), out var parsed) && parsed > 0)
            {
                result.Add(parsed);
            }
        }
        return result.OrderBy(x => x).ToArray();
    }

    public bool GetBool(
        string name,
        bool fallback
    )
    {
        if (!_root.TryGetProperty(name, out var value))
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
        return bool.TryParse(value.ToString(), out var parsed) ? parsed : fallback;
    }

    public string GetString(
        string name,
        string fallback
    )
    {
        if (!_root.TryGetProperty(name, out var value))
        {
            return fallback;
        }
        var text = value.ToString();
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }
}
