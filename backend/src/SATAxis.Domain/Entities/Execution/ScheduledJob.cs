using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Definición de un trabajo recurrente o programado.
/// </summary>
public sealed class ScheduledJob : PublicEntity
{
    [NotMapped]
    [JsonPropertyName("deletionPending")]
    public bool DeletionPending { get; set; }

    [NotMapped]
    [JsonPropertyName("deletionTaskId")]
    public Guid? DeletionTaskId { get; set; }

    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    public bool CreationPending { get; set; }
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a Job.
    /// </summary>
    public string JobType { get; set; } = "Report";
    /// <summary>
    /// Tipo asociado a Schedule.
    /// </summary>
    public string ScheduleType { get; set; } = "Manual";
    /// <summary>
    /// Fecha y hora asociada a CronExpressi.
    /// </summary>
    public string CronExpression { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de Parameters.
    /// </summary>
    public string ParametersJson { get; set; } = "{}";
    public List<Guid> NotificationRecipientUserIds { get; set; } = [];
    /// <summary>
    /// Indica si el planificador puede crear nuevas ejecuciones para este trabajo.
    /// </summary>
    public bool IsEnabled { get; set; } = true;
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Idle";
    /// <summary>
    /// Fecha y hora asociada a LastRun.
    /// </summary>
    public DateTimeOffset? LastRunAt { get; set; }
    /// <summary>
    /// Fecha y hora asociada a NextRun.
    /// </summary>
    public DateTimeOffset? NextRunAt { get; set; }
    /// <summary>
    /// Mensaje resumido producido por la última ejecución del trabajo.
    /// </summary>
    public string LastResultMessage { get; set; } = string.Empty;

    [JsonIgnore]
    public ICollection<ScheduledJobRun>? Runs { get; private set; }
}
