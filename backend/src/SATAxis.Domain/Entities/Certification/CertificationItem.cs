using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Resultado técnico congelado de un acceso evaluado dentro de una ejecución.
/// </summary>
public sealed class CertificationItem : PublicEntity
{
    /// <summary>
    /// Identificador interno de la campaña a la que pertenece el ítem.
    /// </summary>
    public long CertificationCampaignId { get; set; }
    /// <summary>
    /// Identificador obligatorio de la ejecución que evaluó y materializó el acceso.
    /// </summary>
    public long CertificationCampaignRunId { get; set; }
    /// <summary>
    /// Número correlativo del ítem dentro de la ejecución.
    /// </summary>
    public int SequenceNumber { get; set; }
    /// <summary>
    /// Persona cuyo acceso se certifica, cuando pudo resolverse.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Cuenta involucrada en el acceso evaluado, cuando corresponde.
    /// </summary>
    public long? AccountId { get; set; }
    /// <summary>
    /// Plataforma Técnica a la que pertenece el acceso certificado.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Aplicación involucrada en el acceso, cuando corresponde.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Rol técnico involucrado en el acceso, cuando corresponde.
    /// </summary>
    public long? TechnicalRoleId { get; set; }
    /// <summary>
    /// Permiso técnico evaluado, cuando corresponde.
    /// </summary>
    public long? TechnicalPermissionId { get; set; }
    /// <summary>
    /// Clase canónica del acceso representado por el ítem.
    /// </summary>
    public string AccessKind { get; set; } = "TechnicalPermission";
    /// <summary>
    /// Clave canónica utilizada para comparar el acceso esperado con el detectado.
    /// </summary>
    public string CanonicalAccessKey { get; set; } = string.Empty;
    /// <summary>
    /// Código legible o externo del acceso.
    /// </summary>
    public string AccessCode { get; set; } = string.Empty;
    /// <summary>
    /// Nombre legible del acceso.
    /// </summary>
    public string AccessDisplayName { get; set; } = string.Empty;
    /// <summary>
    /// Resultado de comparar el acceso esperado con el detectado.
    /// </summary>
    public string AccessComparisonResult { get; set; } = "Unmapped";
    /// <summary>
    /// Indica si el modelo de acceso esperaba encontrar este acceso.
    /// </summary>
    public bool IsExpectedAccess { get; set; }
    /// <summary>
    /// Indica si el acceso fue detectado en la evidencia de la plataforma.
    /// </summary>
    public bool IsObservedAccess { get; set; }
    /// <summary>
    /// Fuentes del modelo que justifican el acceso esperado, serializadas como JSON.
    /// </summary>
    public string ExpectedAccessSourcesJson { get; set; } = "[]";
    /// <summary>
    /// Fuentes técnicas donde se detectó el acceso, serializadas como JSON.
    /// </summary>
    public string ObservedAccessSourcesJson { get; set; } = "[]";
    /// <summary>
    /// Evidencia utilizada por el motor para evaluar el ítem, serializada como JSON.
    /// </summary>
    public string AccessEvaluationEvidenceJson { get; set; } = "{}";
    /// <summary>
    /// Objetivo físico y operación Query efectivos congelados al evaluar el ítem.
    /// </summary>
    public string FulfillmentTargetSnapshotJson { get; set; } = "{}";
    /// <summary>
    /// Capacidades técnicas efectivas que explican el objetivo certificable, serializadas como JSON.
    /// </summary>
    public string EffectiveCapabilitiesSnapshotJson { get; set; } = "[]";
    /// <summary>
    /// Resoluciones de Roles Técnicos que originaron el objetivo físico, con rutas y huellas auditables.
    /// </summary>
    public string TechnicalRoleResolutionSnapshotJson { get; set; } = "[]";
    /// <summary>
    /// Explicación legible del resultado de la evaluación.
    /// </summary>
    public string EvaluationExplanation { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora de la última evaluación del ítem.
    /// </summary>
    public DateTimeOffset? EvaluatedAt { get; set; }
    /// <summary>
    /// Versión del motor o contrato de evaluación utilizado.
    /// </summary>
    public string EvaluationVersion { get; set; } = "certification-evaluation-v2";
    /// <summary>
    /// Criticidad del acceso dentro de su contexto técnico y de negocio.
    /// </summary>
    public string Criticality { get; set; } = "Medium";
    /// <summary>
    /// Referencia al elemento del paquete de evidencia que respalda el ítem.
    /// </summary>
    public string EvidencePackageItemReference { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CertificationCampaign? CertificationCampaign { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CertificationCampaignRun? CertificationCampaignRun { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }

    [JsonIgnore]
    public Account? Account { get; private set; }

    [JsonIgnore]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore]
    public TechnicalRole? TechnicalRole { get; private set; }

    [JsonIgnore]
    public TechnicalPermission? TechnicalPermission { get; private set; }

    [JsonIgnore]
    public ICollection<CertificationItemAnnotation>? Annotations { get; private set; }

    [JsonIgnore]
    public AccessDeviation? AccessDeviation { get; private set; }
}
