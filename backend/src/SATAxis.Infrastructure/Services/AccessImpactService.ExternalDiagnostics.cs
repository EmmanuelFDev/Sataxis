using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Diagnostics;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private static async Task<string> ReadExternalErrorBodyAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var buffer = new char[65537];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(length), cancellationToken);
            if (read == 0) break;
            length += read;
        }
        return new string(buffer, 0, Math.Min(length, 65536))
            + (length > 65536 ? "\n[Respuesta técnica truncada a 65536 caracteres]" : "");
    }

    private async Task<PlatformExecutionResult> CapturePlatformFailureAsync(Connector connector, string operation,
        IReadOnlyDictionary<string, string> payload, PlatformExecutionResult result, Exception? exception = null)
    {
        var rolledBack = ReadTransactionRollback(exception, result.TransactionRolledBack);
        result = result with { TransactionRolledBack = rolledBack };
        if (_externalErrors is null || result.ExternalError is not null) return result;
        var phase = payload.GetValueOrDefault("externalMutationStarted") == "true"
            ? "Escritura iniciada; resultado por comprobar" : "Antes de iniciar una escritura";
        var context = new ExternalOperationErrorContext(connector.TechnicalConnection.Type, operation, connector.Code,
            connector.PublicId, Guid.TryParse(payload.GetValueOrDefault("correlationId"), out var taskId) ? taskId : null,
            Phase: phase, TransactionRolledBack: rolledBack);
        var secrets = ExternalOperationErrorRedactor.Secrets(payload);
        var diagnostic = exception is null
            ? await _externalErrors.CaptureResultAsync(context, result.Error.Length > 0 ? result.Error : result.Message,
                result.StandardError, result.StandardOutput, result.ExitCode, result.TimedOut, secrets)
            : await _externalErrors.CaptureAsync(exception, context, secrets);
        JsonObject output;
        try
        {
            output = string.IsNullOrWhiteSpace(result.StructuredOutputJson) ? new JsonObject()
                : JsonNode.Parse(result.StructuredOutputJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            output = new JsonObject { ["providerResponse"] = ExternalOperationErrorRedactor.Redact(result.StructuredOutputJson, secrets) };
        }
        output["externalError"] = JsonSerializer.SerializeToNode(diagnostic, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return result with { ExternalError = diagnostic, StructuredOutputJson = output.ToJsonString() };
    }

    internal static bool? ReadTransactionRollback(Exception? exception, bool? fallback)
    {
        for (var depth = 0; exception is not null && depth < 16; depth++, exception = exception.InnerException)
            if (exception.Data["SATAxis.ExternalTransactionRolledBack"] is bool value) return value;
        return fallback;
    }
}
