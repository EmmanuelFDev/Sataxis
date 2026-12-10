using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Orden operativa enviada a uno o más workers.
/// </summary>
public sealed class WorkerControlCommand : BaseEntity
{
    /// <summary>
    /// Tipo asociado a Command.
    /// </summary>
    public string CommandType { get; set; } = WorkerControlCommandTypes.ReloadConfiguration;
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = WorkerControlCommandStatuses.Requested;
    /// <summary>
    /// Identificador del Usuario del Sistema que solicitó el comando.
    /// </summary>
    public long? RequestedBySysUserId { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Requested.
    /// </summary>
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora asociada a Acknowledged.
    /// </summary>
    public DateTimeOffset? AcknowledgedAt { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Completed.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>
    /// Nombre de la instancia de Worker destinataria; vacío indica que el comando no apunta a una instancia específica.
    /// </summary>
    public string TargetWorkerName { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a Reas.
    /// </summary>
    public string Reason { get; set; } = string.Empty;
    /// <summary>
    /// Mensaje devuelto cuando el Worker procesa correctamente el comando.
    /// </summary>
    public string ResultMessage { get; set; } = string.Empty;
    /// <summary>
    /// Mensaje del error producido al procesar el comando.
    /// </summary>
    public string ErrorMessage { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de Details.
    /// </summary>
    public string DetailsJson { get; set; } = "{}";

    [JsonIgnore]
    public SysUser? RequestedBySysUser { get; private set; }
}
