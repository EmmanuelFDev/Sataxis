using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Evento técnico producido durante el procesamiento de una unidad de cola.
/// </summary>
public sealed class ExecutionQueueItemLog : BaseEntity
{
    /// <summary>
    /// Identificador del trabajo de cola que produjo el evento.
    /// </summary>
    public long ExecutionQueueItemId { get; set; }
    /// <summary>
    /// Fecha y hora UTC en que se registró el evento.
    /// </summary>
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Nivel técnico del evento, por ejemplo Information, Warning o Error.
    /// </summary>
    public string Level { get; set; } = "Information";
    /// <summary>
    /// Mensaje operativo legible asociado al evento.
    /// </summary>
    public string Message { get; set; } = string.Empty;
    /// <summary>
    /// Detalle técnico estructurado del evento, serializado como JSON.
    /// </summary>
    public string DetailsJson { get; set; } = "{}";

    [JsonIgnore]
    public ExecutionQueueItem? ExecutionQueueItem { get; private set; }
}
