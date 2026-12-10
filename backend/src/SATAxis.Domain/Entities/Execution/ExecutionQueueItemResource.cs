using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Recurso lógico o técnico que un trabajo debe reservar para ejecutarse sin carreras conocidas.
/// </summary>
public sealed class ExecutionQueueItemResource : BaseEntity
{
    public long ExecutionQueueItemId { get; set; }
    public string ResourceKey { get; set; } = string.Empty;
    public long ResourceSequence { get; set; }
    public string AccessMode { get; set; } = ExecutionResourceAccessModes.Exclusive;
    public bool IsPrimary { get; set; }
    public string SafeDescription { get; set; } = string.Empty;

    [JsonIgnore]
    public ExecutionQueueItem? ExecutionQueueItem { get; private set; }
}
