using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Operations;

/// <summary>Resultado del ejecutor ya registrado; sólo queda el cierre transaccional de la cola.</summary>
public sealed record ExecutionQueueCompletionCheckpoint(
    Guid QueueId, string JobType, string EntityType, long? EntityId, string PayloadHash,
    CompleteExecutionQueueItemRequest Outcome)
{
    public const string ResultProperty = "workerCompletionCheckpoint";
    public const string InvalidScopeMessage = "El resultado registrado no coincide con la operación original; no se permite repetir el ejecutor.";
    public const string DependencyWaitMessage = "El resultado registrado contiene una espera, no un cierre. Requiere recuperación antes de continuar.";

    public static bool Contains(string? json)
    {
        try { return JsonNode.Parse(json ?? "{}") is JsonObject root && root.ContainsKey(ResultProperty); }
        catch (JsonException) { return false; }
    }

    public static ExecutionQueueCompletionCheckpoint Create(Guid queueId, string jobType, string entityType,
        long? entityId, string payload, CompleteExecutionQueueItemRequest outcome)
    {
        if (ExecutionQueueDependencyWait.IsPending(jobType, outcome.ResultJson))
            throw new InvalidOperationException(DependencyWaitMessage);
        return new(queueId, jobType, entityType, entityId, Hash(payload), outcome with { ExpectedAttempt = null });
    }

    public static CompleteExecutionQueueItemRequest? Read(string? json, Guid queueId, string jobType,
        string entityType, long? entityId, string payload)
    {
        var outcome = ReadRegisteredOutcome(json, queueId, jobType, entityType, entityId, payload);
        return outcome is not null && !ExecutionQueueDependencyWait.IsPending(jobType, outcome.ResultJson)
            ? outcome : null;
    }

    // Sólo para identificar evidencia anterior defectuosa; nunca autoriza repetir el ejecutor.
    public static CompleteExecutionQueueItemRequest? ReadDependencyWait(string? json, Guid queueId, string jobType,
        string entityType, long? entityId, string payload)
    {
        var outcome = ReadRegisteredOutcome(json, queueId, jobType, entityType, entityId, payload);
        return outcome is not null && ExecutionQueueDependencyWait.IsPending(jobType, outcome.ResultJson)
            ? outcome : null;
    }

    private static CompleteExecutionQueueItemRequest? ReadRegisteredOutcome(string? json, Guid queueId, string jobType,
        string entityType, long? entityId, string payload)
    {
        try
        {
            var checkpoint = (JsonNode.Parse(json ?? "{}") as JsonObject)?[ResultProperty]
                ?.Deserialize<ExecutionQueueCompletionCheckpoint>();
            return checkpoint is { Outcome.Success: true } && checkpoint.QueueId == queueId
                && checkpoint.JobType == jobType && checkpoint.EntityType == entityType && checkpoint.EntityId == entityId
                && checkpoint.PayloadHash == Hash(payload) ? checkpoint.Outcome : null;
        }
        catch (JsonException) { return null; }
    }

    public string Write(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? new JsonObject();
        root[ResultProperty] = JsonSerializer.SerializeToNode(this);
        return root.ToJsonString();
    }

    private static string Hash(string payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
}
