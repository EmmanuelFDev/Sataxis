using System.Text.Json;

namespace SATAxis.Application.Operations;

/// <summary>Conserva juntos el Motivo y su procedencia al crear una operación derivada.</summary>
public sealed record OperationReasonContinuation(string Reason, OperationReasonContext Context)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static OperationReasonContinuation? FromPayload(string payload, Guid sourceTaskId)
    {
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        if ((!root.TryGetProperty("reason", out var reason) && !root.TryGetProperty("Reason", out reason))
            || reason.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)
            || (!root.TryGetProperty("reasonContext", out var context) && !root.TryGetProperty("ReasonContext", out context))
            || context.ValueKind != JsonValueKind.Object)
            return null;

        var saved = JsonSerializer.Deserialize<OperationReasonContext>(context.GetRawText(), Options);
        if (saved is null) return null;
        var text = reason.ValueKind == JsonValueKind.Null ? string.Empty : reason.GetString() ?? string.Empty;
        if (saved.AuthorKind == "Human" && (!saved.AuthorUserId.HasValue || string.IsNullOrWhiteSpace(text)))
            throw new InvalidOperationException("El Motivo humano no conserva texto y autor válidos.");
        return new(text, saved with
        {
            Origin = saved.AuthorKind == "Human" ? "HumanReused" : saved.Origin,
            OriginTaskId = saved.OriginTaskId ?? sourceTaskId
        });
    }
}
