using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

// Una tarea reutilizada conserva todos los cambios con los que quedó asociada.
public sealed class AccessRemediationTaskOrigin : BaseEntity
{
    [JsonIgnore]
    public long ExecutionQueueItemId { get; set; }
    [JsonIgnore]
    public long AccessRemediationTaskId { get; set; }
    [JsonIgnore]
    public ExecutionQueueItem ExecutionQueueItem { get; } = null!;
    [JsonIgnore]
    public AccessRemediationTask AccessRemediationTask { get; } = null!;
}
