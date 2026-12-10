using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record ConnectorRunDiagnosticView(string Id, string OccurredAt, string CorrelationId,
    ConnectorRunDiagnosticContext Context, IReadOnlyList<ConnectorRunDiagnosticCause> Causes, string Trace)
{
    // Conserva el contrato de presentación del diagnóstico histórico, incluidos
    // sus textos originales. No devuelve propiedades ajenas a esa presentación.
    public static ConnectorRunDiagnosticView? TryRead(string body, Guid runId)
    {
        try
        {
            using var document = JsonDocument.Parse(body); var root = document.RootElement;
            static bool Text(JsonElement node, string property) => node.ValueKind == JsonValueKind.Object
                && node.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String;
            static string Read(JsonElement node, string property) => node.GetProperty(property).GetString()!;
            if (!new[] { "id", "occurredAt", "correlationId", "trace" }.All(property => Text(root, property))
                || !root.TryGetProperty("context", out var context)
                || !new[] { "provider", "operation", "phase", "runId" }.All(property => Text(context, property))
                || Read(context, "runId") != runId.ToString()
                || new[] { "rfcName", "tableName" }.Any(property => context.TryGetProperty(property, out var optional) && optional.ValueKind != JsonValueKind.String)
                || !root.TryGetProperty("causes", out var causes) || causes.ValueKind != JsonValueKind.Array) return null;
            var rows = new List<ConnectorRunDiagnosticCause>();
            foreach (var cause in causes.EnumerateArray())
            {
                if (!new[] { "type", "message", "nativeCode" }.All(property => Text(cause, property))) return null;
                rows.Add(new(Read(cause, "type"), Read(cause, "message"), Read(cause, "nativeCode")));
            }
            return new(Read(root, "id"), Read(root, "occurredAt"), Read(root, "correlationId"),
                new(Read(context, "provider"), Read(context, "operation"), Read(context, "phase"), Read(context, "runId"),
                    context.TryGetProperty("rfcName", out var rfc) ? rfc.GetString() : null,
                    context.TryGetProperty("tableName", out var table) ? table.GetString() : null), rows, Read(root, "trace"));
        }
        catch (JsonException) { return null; }
    }
}

public sealed record ConnectorRunDiagnosticContext(string Provider, string Operation, string Phase, string RunId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RfcName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TableName = null);
public sealed record ConnectorRunDiagnosticCause(string Type, string Message, string NativeCode);
public sealed record ConnectorRunDiagnosticResponse(ConnectorRunDiagnosticView? Diagnostic);
