using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Unidad de trabajo asincrónica para ejecutar cambios, conectores u operaciones de backend.
/// </summary>
public sealed class ExecutionQueueItem : PublicEntity
{
    /// <summary>
    /// Nombre asociado a Queue.
    /// </summary>
    public string QueueName { get; set; } = "default";
    /// <summary>
    /// Tipo asociado a Job.
    /// </summary>
    public string JobType { get; set; } = string.Empty;
    /// <summary>
    /// Operación funcional tipada que realizará el trabajo.
    /// </summary>
    public string OperationType { get; set; } = string.Empty;
    /// <summary>
    /// Versión del contrato de la operación tipada.
    /// </summary>
    public int OperationVersion { get; set; } = 1;
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = ExecutionQueueStatuses.Queued;
    /// <summary>
    /// Valor almacenado en Priority.
    /// </summary>
    public string Priority { get; set; } = "Normal";
    /// <summary>
    /// Valor almacenado en PriorityWeight.
    /// </summary>
    public int PriorityWeight { get; set; } = 100;
    /// <summary>
    /// Representación JSON de Payload.
    /// </summary>
    public string PayloadJson { get; set; } = "{}";

    [JsonIgnore]
    public string ChangeReferenceNamesJson { get; set; } = "{}";
    /// <summary>
    /// Conjunto canónico de recursos cuya ejecución debe reservar de forma exclusiva.
    /// </summary>
    public string ResourceKeysJson { get; set; } = "[]";
    /// <summary>
    /// Identificador del Usuario del Sistema que solicitó el trabajo; puede ser nulo para trabajos internos.
    /// </summary>
    public long? RequestedBySysUserId { get; set; }
    /// <summary>
    /// Valor almacenado en RequestSource.
    /// </summary>
    public string RequestSource { get; set; } = "UI";
    /// <summary>
    /// Tipo asociado a Entity.
    /// </summary>
    public string EntityType { get; set; } = string.Empty;
    /// <summary>
    /// Identificador opcional asociado a Entity.
    /// </summary>
    public long? EntityId { get; set; }
    /// <summary>
    /// Orden inmutable asignado al registrar el cambio sobre la entidad lógica.
    /// </summary>
    public long? EntitySequence { get; set; }
    /// <summary>
    /// Cambio anterior de la misma entidad que debe resolverse primero.
    /// </summary>
    public long? PredecessorExecutionQueueItemId { get; set; }
    /// <summary>
    /// Huella canónica del estado base aprobado para ejecutar el cambio.
    /// </summary>
    public string BaseSnapshotHash { get; set; } = string.Empty;
    /// <summary>
    /// Identificador del trabajo de cola que originó este trabajo derivado o encadenado.
    /// </summary>
    public long? ParentExecutionQueueItemId { get; set; }
    /// <summary>
    /// Identificador asociado a Correlation.
    /// </summary>
    public string CorrelationId { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a Available.
    /// </summary>
    public DateTimeOffset AvailableAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora asociada a Started.
    /// </summary>
    public DateTimeOffset? StartedAt { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Finished.
    /// </summary>
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>Fallo concreto al que responde un reintento manual; no se calcula una incidencia.</summary>
    public string RecoveryOfFailureEventKey { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en LockedUntil.
    /// </summary>
    public DateTimeOffset? LockedUntil { get; set; }
    /// <summary>
    /// Nombre de la instancia de Worker que posee actualmente la reserva de ejecución.
    /// </summary>
    public string LockedByWorkerName { get; set; } = string.Empty;
    /// <summary>
    /// Intentos realmente iniciados mediante una reserva del Worker.
    /// </summary>
    public int Attempts { get; set; }
    /// <summary>
    /// Total autorizado: presupuesto inicial y oportunidades adicionales manuales o de reanudación.
    /// </summary>
    public int MaxAttempts { get; set; } = 3;
    /// <summary>
    /// Fecha y hora asociada a LastHeartbeat.
    /// </summary>
    public DateTimeOffset? LastHeartbeatAt { get; set; }
    /// <summary>
    /// Valor almacenado en ProgressPercent.
    /// </summary>
    public int ProgressPercent { get; set; }
    /// <summary>
    /// Valor almacenado en ProgressCurrent.
    /// </summary>
    public long ProgressCurrent { get; set; }
    /// <summary>
    /// Valor almacenado en ProgressTotal.
    /// </summary>
    public long ProgressTotal { get; set; }
    /// <summary>
    /// Valor almacenado en ProgressMessage.
    /// </summary>
    public string ProgressMessage { get; set; } = string.Empty;
    /// <summary>
    /// Trabajo activo que reserva actualmente un recurso incompatible.
    /// </summary>
    public long? WaitingForExecutionQueueItemId { get; set; }
    /// <summary>
    /// Descripción segura del recurso por el que el trabajo permanece en espera.
    /// </summary>
    public string WaitingForResource { get; set; } = string.Empty;
    /// <summary>
    /// Código estable del motivo por el que el trabajo permanece en espera.
    /// </summary>
    public string WaitingReasonCode { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a LastProgress.
    /// </summary>
    public DateTimeOffset? LastProgressAt { get; set; }
    /// <summary>
    /// Valor almacenado en PauseRequested.
    /// </summary>
    public bool PauseRequested { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Paused.
    /// </summary>
    public DateTimeOffset? PausedAt { get; set; }
    /// <summary>
    /// Motivo funcional u operativo por el que el trabajo permanece pausado.
    /// </summary>
    public string PauseReason { get; set; } = string.Empty;
    /// <summary>
    /// Indica si se permite celRequested.
    /// </summary>
    public bool CancelRequested { get; set; }
    /// <summary>
    /// Indica si se permite celRequestedAt.
    /// </summary>
    public DateTimeOffset? CancelRequestedAt { get; set; }
    /// <summary>
    /// Indica si se permite celReason.
    /// </summary>
    public string CancelReason { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de Result.
    /// </summary>
    public string ResultJson { get; set; } = "{}";
    /// <summary>
    /// Mensaje del último error que impidió completar el trabajo.
    /// </summary>
    public string ErrorMessage { get; set; } = string.Empty;

    [JsonIgnore]
    public SysUser? RequestedBySysUser { get; private set; }

    [JsonIgnore]
    public ExecutionQueueItem? PredecessorExecutionQueueItem { get; private set; }

    [JsonIgnore]
    public ExecutionQueueItem? ParentExecutionQueueItem { get; private set; }

    [JsonIgnore]
    public ExecutionQueueItem? WaitingForExecutionQueueItem { get; private set; }

    [JsonIgnore]
    public ICollection<ExecutionQueueItemLog>? Logs { get; private set; }

    [JsonIgnore]
    public ICollection<ExecutionQueueItemResource>? Resources { get; private set; }

    [JsonIgnore]
    public AccessChangeEntitySnapshot? AccessChangeEntitySnapshot { get; private set; }
}
