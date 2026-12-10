using System.Text.Json.Serialization;

namespace SATAxis.Application.Abstractions;

public sealed class ExecutionQueueLeaseLostException : InvalidOperationException
{
    public ExecutionQueueLeaseLostException(
        long internalExecutionQueueItemId,
        string workerName,
        string? currentOwner = null
    )
        : base($"El trabajo #{internalExecutionQueueItemId} ya no pertenece al Worker '{workerName}'" +
               (string.IsNullOrWhiteSpace(currentOwner) ? "." : $". Propietario actual: '{currentOwner}'."))
    {
        InternalExecutionQueueItemId = internalExecutionQueueItemId;
        WorkerName = workerName;
        CurrentOwner = currentOwner ?? string.Empty;
    }

    [JsonIgnore]
    public long InternalExecutionQueueItemId { get; }

    public string WorkerName { get; }

    public string CurrentOwner { get; }
}
