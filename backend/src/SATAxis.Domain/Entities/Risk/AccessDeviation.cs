using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Diferencia gobernable entre el acceso observado y el esperado.
/// </summary>
public sealed class AccessDeviation : PublicEntity
{
    public long? AccessDeviationCaseId { get; set; }
    public long? ConnectorId { get; set; }
    public DateTimeOffset? SourceDetectedAt { get; set; }
    public DateTimeOffset? SourceEvidenceAt { get; set; }
    [JsonIgnore] public AccessDeviationCase? TrackingCase { get; set; }
    [JsonIgnore] public ICollection<AccessDeviationDetection> Detections { get; set; } = new List<AccessDeviationDetection>();
    /// <summary>
    /// Número funcional único usado para identificar y auditar el desvío.
    /// </summary>
    public string DeviationNumber { get; set; } = string.Empty;
    /// <summary>
    /// Ejecución de reconciliación que originó el desvío, cuando corresponde.
    /// </summary>
    public long? AccessReconciliationRunId { get; set; }
    /// <summary>
    /// Campaña de certificación en la que se detectó el desvío, cuando corresponde.
    /// </summary>
    public long? CertificationCampaignId { get; set; }
    /// <summary>
    /// Ítem de certificación que contiene el hallazgo, cuando corresponde.
    /// </summary>
    public long? CertificationItemId { get; set; }
    /// <summary>
    /// Clasificación funcional de la diferencia detectada.
    /// </summary>
    public string DeviationType { get; set; } = AccessDeviationTypes.MatrixMismatch;
    /// <summary>
    /// Estado del ciclo de análisis y resolución del desvío.
    /// </summary>
    public string Status { get; set; } = AccessDeviationStatuses.Open;
    /// <summary>
    /// Severidad asignada al hallazgo para su priorización.
    /// </summary>
    public string Severity { get; set; } = "Medium";
    /// <summary>
    /// Persona afectada por el acceso detectado, cuando pudo identificarse.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Cuenta afectada por el acceso detectado, cuando corresponde.
    /// </summary>
    public long? AccountId { get; set; }
    /// <summary>
    /// Plataforma Técnica donde existe la diferencia de acceso.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Aplicación de negocio afectada por el desvío, cuando corresponde.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Vinculación Aplicación-Conector para la cual falta o resulta ambigua la Cuenta receptora.
    /// </summary>
    public long? BusinessApplicationConnectorId { get; set; }
    /// <summary>
    /// Rol técnico físico involucrado en la diferencia, cuando el objetivo certificable es un Rol Técnico.
    /// </summary>
    public long? TechnicalRoleId { get; set; }
    /// <summary>
    /// Permiso técnico involucrado en la diferencia, cuando pudo resolverse.
    /// </summary>
    public long? TechnicalPermissionId { get; set; }
    /// <summary>
    /// Usuario del Sistema responsable de analizar o resolver el desvío.
    /// </summary>
    public long? AssignedSysUserId { get; set; }
    /// <summary>
    /// Fecha límite acordada para resolver o aceptar el desvío.
    /// </summary>
    public DateTimeOffset? DueDate { get; set; }
    /// <summary>
    /// Explicación del acceso observado, del esperado y de la diferencia encontrada.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Acción sugerida por la evaluación para regularizar el acceso.
    /// </summary>
    public string RecommendedAction { get; set; } = string.Empty;
    /// <summary>
    /// Notas que documentan la decisión o resolución final.
    /// </summary>
    public string ResolutionNotes { get; set; } = string.Empty;

    [JsonIgnore]
    public AccessReconciliationRun? AccessReconciliationRun { get; private set; }

    [JsonIgnore]
    public CertificationCampaign? CertificationCampaign { get; private set; }

    [JsonIgnore]
    public CertificationItem? CertificationItem { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }

    [JsonIgnore]
    public Account? Account { get; private set; }

    [JsonIgnore]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore]
    public BusinessApplicationConnector? BusinessApplicationConnector { get; private set; }

    [JsonIgnore]
    public TechnicalRole? TechnicalRole { get; private set; }

    [JsonIgnore]
    public TechnicalPermission? TechnicalPermission { get; private set; }

    [JsonIgnore]
    public SysUser? AssignedSysUser { get; private set; }

    [JsonIgnore]
    public ICollection<AccessPolicyException>? PolicyExceptions { get; private set; }

    [JsonIgnore]
    public ICollection<SoDViolation>? SoDViolations { get; private set; }

    [JsonIgnore]
    public ICollection<AccessRemediationTask>? RemediationTasks { get; private set; }
}
