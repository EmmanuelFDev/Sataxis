using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Fotografía antes, después y de reversión del modelo interno afectado por una tarea gobernada de acceso.
/// </summary>
public sealed class AccessChangeEntitySnapshot
{
    /// <summary>
    /// Identificador numérico interno de la entidad.
    /// </summary>
    public long Id { get; set; }
    /// <summary>
    /// Identificador asociado a ExecutionQueueItem.
    /// </summary>
    public long ExecutionQueueItemId { get; set; }
    /// <summary>
    /// Tipo asociado a Entity.
    /// </summary>
    public string EntityType { get; set; } = string.Empty;
    /// <summary>
    /// Identificador asociado a Entity.
    /// </summary>
    public long EntityId { get; set; }
    /// <summary>
    /// Representación JSON de Before.
    /// </summary>
    public string BeforeJson { get; set; } = "{}";
    /// <summary>
    /// Representación JSON de After.
    /// </summary>
    public string AfterJson { get; set; } = "{}";

    [JsonIgnore]
    public string ChangeReferenceNamesJson { get; set; } = "{}";
    /// <summary>
    /// Representación JSON de Reversal.
    /// </summary>
    public string ReversalJson { get; set; } = "{}";
    /// <summary>
    /// Huella canónica del estado base usado al aprobar la tarea.
    /// </summary>
    public string BaseSnapshotHash { get; set; } = string.Empty;
    /// <summary>
    /// Huella canónica del estado efectivo que dejó la tarea aplicada.
    /// </summary>
    public string EffectiveSnapshotHash { get; set; } = string.Empty;
    /// <summary>Checkpoint transaccional del aplicador; no modifica la fila operativa del Worker.</summary>
    [JsonIgnore]
    public string? ApplicationCheckpointJson { get; set; }
    /// <summary>
    /// Revisión del contrato de fotografía y rebase.
    /// </summary>
    public int Revision { get; set; } = 1;
    /// <summary>
    /// Tarea previa desde la que se revalidó benignamente esta fotografía.
    /// </summary>
    public long? RebasedFromExecutionQueueItemId { get; set; }
    public string Status { get; set; } = AccessChangeSnapshotStatuses.PendingApproval;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora asociada a Applied.
    /// </summary>
    public DateTimeOffset? AppliedAt { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Reverted.
    /// </summary>
    public DateTimeOffset? RevertedAt { get; set; }
    /// <summary>
    /// Indica si la entidad fue eliminada lógicamente.
    /// </summary>
    public bool IsDeleted { get; set; }
    /// <summary>
    /// Versión binaria usada para controlar la concurrencia de la entidad.
    /// </summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    [JsonIgnore]
    public ExecutionQueueItem? ExecutionQueueItem { get; private set; }

    [JsonIgnore]
    public ExecutionQueueItem? RebasedFromExecutionQueueItem { get; private set; }
}
