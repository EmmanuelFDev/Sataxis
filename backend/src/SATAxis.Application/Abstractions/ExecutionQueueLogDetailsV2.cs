using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueLogDetailsV2(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("resumen")] string Summary,
    [property: JsonPropertyName("datos")] ExecutionQueueLogBusinessDataV2 BusinessData,
    [property: JsonPropertyName("tecnico")] ExecutionQueueLogTechnicalDataV2 TechnicalData,
    [property: JsonPropertyName("accionRecomendada")] string RecommendedAction,
    [property: JsonPropertyName("diagnostico")] ExecutionQueueLogDiagnosticV2? Diagnostic)
{
    public const int CurrentSchemaVersion = 2;
}

public sealed record ExecutionQueueLogBusinessDataV2(
    [property: JsonPropertyName("resultado")] string Result,
    [property: JsonPropertyName("estado")] string Status,
    [property: JsonPropertyName("progreso")] string Progress,
    [property: JsonPropertyName("intento")] string Attempt);

public sealed record ExecutionQueueLogTechnicalDataV2(
    [property: JsonPropertyName("codigo")] string ErrorCode,
    [property: JsonPropertyName("reintentable")] bool? Retryable,
    [property: JsonPropertyName("correlacion")] string CorrelationId,
    [property: JsonPropertyName("worker")] string WorkerName,
    [property: JsonPropertyName("cola")] string QueueName,
    [property: JsonPropertyName("tipo")] string JobType,
    [property: JsonPropertyName("inicio")] DateTimeOffset? StartedAt,
    [property: JsonPropertyName("fin")] DateTimeOffset? FinishedAt);

public sealed record ExecutionQueueLogDiagnosticV2(
    [property: JsonPropertyName("tipo")] string Type,
    [property: JsonPropertyName("mensaje")] string Message,
    [property: JsonPropertyName("texto")] string? Text,
    [property: JsonPropertyName("datos")] JsonElement? Data);
