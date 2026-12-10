using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Ejecución concreta de un trabajo programado.
/// </summary>
public sealed class ScheduledJobRun : PublicEntity
{
    /// <summary>
    /// Identificador asociado a ScheduledJob.
    /// </summary>
    public long ScheduledJobId { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Started.
    /// </summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora asociada a Finished.
    /// </summary>
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Running";
    /// <summary>
    /// Mensaje que resume el resultado de esta ejecución programada.
    /// </summary>
    public string ResultMessage { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de Details.
    /// </summary>
    public string DetailsJson { get; set; } = "{}";

    [JsonIgnore]
    public ScheduledJob? ScheduledJob { get; private set; }
}
