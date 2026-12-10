using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Campaña que define alcance, responsables y reglas para certificar accesos.
/// </summary>
public sealed class CertificationCampaign : PublicEntity
{
    /// <summary>El borrador reservado todavía no admite edición, programación ni ejecución.</summary>
    [JsonIgnore]
    public bool CreationPending { get; set; }

    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Identificador estable de la solicitud de creación para evitar duplicados por reintentos.
    /// </summary>
    public Guid CreationRequestId { get; set; } = Guid.NewGuid();
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Tipo funcional de la entidad.
    /// </summary>
    public string Type { get; set; } = "OrganizationalToTechnical";
    /// <summary>
    /// Representación JSON de Scope.
    /// </summary>
    public string ScopeJson { get; set; } = "{}";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = CertificationCampaignStatuses.Draft;
    /// <summary>
    /// Fecha de inicio de la vigencia.
    /// </summary>
    public DateTimeOffset? StartDate { get; set; }
    /// <summary>
    /// Fecha de fin de la vigencia.
    /// </summary>
    public DateTimeOffset? EndDate { get; set; }
    /// <summary>
    /// Expresión cron extendida de cinco campos que representa la programación.
    /// </summary>
    public string Schedule { get; set; } = string.Empty;
    /// <summary>
    /// Frecuencia calendario de la recurrencia activa.
    /// </summary>
    public string RecurrenceFrequency { get; set; } = string.Empty;
    /// <summary>
    /// Día de la semana usado por una programación semanal o relativa.
    /// </summary>
    public string RecurrenceWeekDay { get; set; } = string.Empty;
    /// <summary>
    /// Forma de elegir el día: DayOfMonth o Relative.
    /// </summary>
    public string RecurrenceDayMode { get; set; } = string.Empty;
    /// <summary>
    /// Día numérico solicitado para una programación mensual o anual.
    /// </summary>
    public int? RecurrenceDayOfMonth { get; set; }
    /// <summary>
    /// Ordinal usado por una programación relativa: First, Second, Third, Fourth o Last.
    /// </summary>
    public string RecurrenceWeekOrdinal { get; set; } = string.Empty;
    /// <summary>
    /// Intervalo de meses de una programación mensual.
    /// </summary>
    public int RecurrenceMonthInterval { get; set; } = 1;
    /// <summary>
    /// Mes anual o mes de inicio de un intervalo mensual.
    /// </summary>
    public int? RecurrenceMonth { get; set; }
    /// <summary>
    /// Fecha y hora local que ancla el día y horario de la recurrencia.
    /// </summary>
    public DateTime? RecurrenceStartLocal { get; set; }
    /// <summary>
    /// Última fecha local permitida para generar una ocurrencia.
    /// </summary>
    public DateTime? RecurrenceEndLocalDate { get; set; }
    /// <summary>
    /// Cantidad máxima de ocurrencias de calendario, incluidas las omitidas.
    /// </summary>
    public int? RecurrenceMaxOccurrences { get; set; }
    /// <summary>
    /// Revisión de la configuración recurrente que aplica sólo a ocurrencias futuras.
    /// </summary>
    public int RecurrenceRevision { get; set; }
    /// <summary>
    /// Último número de ocurrencia generado u omitido por el planificador.
    /// </summary>
    public int RecurrenceGeneratedOccurrences { get; set; }
    /// <summary>
    /// Estado independiente del ciclo de ejecución: Active, Paused, Cancelled o Completed.
    /// </summary>
    public string RecurrenceStatus { get; set; } = string.Empty;
    /// <summary>
    /// Próxima ocurrencia UTC que debe descubrir el Worker.
    /// </summary>
    public DateTimeOffset? NextOccurrenceAt { get; set; }
    /// <summary>
    /// Empresa que delimita la propiedad y el alcance operativo de la campaña.
    /// </summary>
    public long? CompanyId { get; set; }
    /// <summary>
    /// Identificador de la persona responsable de negocio de la campaña.
    /// </summary>
    public long? OwnerPersonId { get; set; }
    /// <summary>
    /// Campaña de la cual se clonó esta versión, sin modificar su historia.
    /// </summary>
    public long? SourceCertificationCampaignId { get; set; }
    /// <summary>
    /// Número de versión dentro de la cadena de clonación.
    /// </summary>
    public int VersionNumber { get; set; } = 1;
    /// <summary>
    /// Fecha y hora asociada a LastExecuted.
    /// </summary>
    public DateTimeOffset? LastExecutedAt { get; set; }
    /// <summary>
    /// Estado asociado a LastExecution.
    /// </summary>
    public string LastExecutionStatus { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de LastExecutionSummary.
    /// </summary>
    public string LastExecutionSummaryJson { get; set; } = "{}";
    /// <summary>
    /// Fecha y hora asociada a EvaluationVersi.
    /// </summary>
    public string EvaluationVersion { get; set; } = "certification-evaluation-v2";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Company? Company { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? OwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CertificationCampaign? SourceCampaign { get; private set; }

    [JsonIgnore]
    public ICollection<CertificationCampaignRun>? Runs { get; private set; }

    [JsonIgnore]
    public ICollection<CertificationCampaignEvent>? Events { get; private set; }
}
