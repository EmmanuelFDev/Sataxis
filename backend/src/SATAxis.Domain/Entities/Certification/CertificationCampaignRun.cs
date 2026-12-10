using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Ejecución concreta y medible de una campaña de certificación.
/// </summary>
public sealed class CertificationCampaignRun : PublicEntity
{
    /// <summary>
    /// Identificador interno de la campaña que originó esta ejecución.
    /// </summary>
    public long CertificationCampaignId { get; set; }
    /// <summary>
    /// Ocurrencia UTC de la recurrencia que originó esta ejecución.
    /// </summary>
    public DateTimeOffset? ScheduledOccurrenceAt { get; set; }
    /// <summary>
    /// Revisión del calendario recurrente aplicada a esta ejecución.
    /// </summary>
    public int? RecurrenceRevision { get; set; }
    /// <summary>
    /// Empresa congelada al iniciar la ejecución.
    /// </summary>
    public long? CompanyIdSnapshot { get; set; }
    /// <summary>
    /// Persona responsable congelada al iniciar la ejecución.
    /// </summary>
    public long? OwnerPersonIdSnapshot { get; set; }
    /// <summary>Solicitante causal de la evaluación manual; nulo para evaluaciones automáticas.</summary>
    public long? RequestedBySysUserIdSnapshot { get; set; }
    /// <summary>
    /// Expresión cron congelada al iniciar esta ejecución.
    /// </summary>
    public string RecurrenceCronExpressionSnapshot { get; set; } = string.Empty;
    /// <summary>
    /// Identificador de la zona horaria general usada para resolver la ocurrencia recurrente.
    /// </summary>
    public string SystemTimeZoneIdSnapshot { get; set; } = string.Empty;
    /// <summary>
    /// Número legible que identifica la ejecución dentro de la operación de certificación.
    /// </summary>
    public string RunNumber { get; set; } = string.Empty;
    /// <summary>
    /// Estado actual del procesamiento de la ejecución.
    /// </summary>
    public string Status { get; set; } = CertificationCampaignRunStatuses.Queued;
    /// <summary>
    /// Origen que disparó la ejecución, por ejemplo la interfaz, una programación o la API.
    /// </summary>
    public string TriggerSource { get; set; } = "UI";
    /// <summary>
    /// Fecha y hora en que comenzó la ejecución.
    /// </summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora en que terminó la ejecución, si ya finalizó.
    /// </summary>
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>
    /// Usuario del sistema que verificó el conjunto completo de resultados.
    /// </summary>
    public long? VerifiedBySysUserId { get; set; }
    /// <summary>
    /// Momento UTC en que se verificó la ejecución completa.
    /// </summary>
    public DateTimeOffset? VerifiedAt { get; set; }
    /// <summary>
    /// Comentario auditable registrado al verificar la ejecución.
    /// </summary>
    public string VerificationComment { get; set; } = string.Empty;
    /// <summary>
    /// Cantidad total de ítems de evaluación, incluidos hallazgos de cuentas.
    /// </summary>
    public int TotalItems { get; set; }
    /// <summary>
    /// Cantidad de ítems que pudieron evaluarse con evidencia disponible.
    /// </summary>
    public int EvaluatedCount { get; set; }
    /// <summary>
    /// Cantidad de ítems que quedaron sin evaluar por falta de evidencia de su plataforma.
    /// </summary>
    public int NotEvaluableCount { get; set; }
    /// <summary>
    /// Cantidad de accesos presentes y esperados.
    /// </summary>
    public int CompliantCount { get; set; }
    /// <summary>
    /// Cantidad de accesos esperados que no fueron detectados.
    /// </summary>
    public int MissingCount { get; set; }
    /// <summary>
    /// Cantidad de accesos detectados que no eran esperados.
    /// </summary>
    public int ExcessCount { get; set; }
    /// <summary>
    /// Cantidad de accesos sin una identidad válida asociada.
    /// </summary>
    public int OrphanCount { get; set; }
    /// <summary>
    /// Cantidad de accesos incompatibles con una regla de seguridad vigente.
    /// </summary>
    public int ForbiddenCount { get; set; }
    /// <summary>
    /// Cantidad de remediaciones generadas por la ejecución.
    /// </summary>
    public int RemediationCount { get; set; }
    /// <summary>
    /// Estado de cobertura de evidencia de la ejecución.
    /// </summary>
    public string EvidenceStatus { get; set; } = CertificationEvidenceStatuses.None;
    /// <summary>
    /// Cantidad de fuentes que aportaron una captura utilizable para esta ejecución.
    /// </summary>
    public int AvailableEvidenceSourceCount { get; set; }
    /// <summary>
    /// Cantidad de fuentes que no pudieron aportar evidencia para esta ejecución.
    /// </summary>
    public int UnavailableEvidenceSourceCount { get; set; }
    /// <summary>
    /// Snapshot inmutable de las fuentes y los ConnectorRun utilizados por esta ejecución.
    /// </summary>
    public string EvidenceSourcesJson { get; set; } = "[]";
    /// <summary>
    /// Ejecución anterior que originó este reintento, cuando corresponde.
    /// </summary>
    public long? RetryOfCertificationCampaignRunId { get; set; }
    /// <summary>
    /// Versión del motor o contrato de evaluación utilizado.
    /// </summary>
    public string EvaluationVersion { get; set; } = "certification-evaluation-v2";
    /// <summary>
    /// Copia JSON del alcance resuelto al iniciar la ejecución.
    /// </summary>
    public string ScopeSnapshotJson { get; set; } = "{}";
    /// <summary>
    /// Resumen JSON de los resultados de la ejecución.
    /// </summary>
    public string SummaryJson { get; set; } = "{}";
    /// <summary>
    /// Mensaje del error que impidió completar la ejecución; queda vacío cuando no hubo error.
    /// </summary>
    public string ErrorMessage { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CertificationCampaign? CertificationCampaign { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CertificationCampaignRun? RetryOfCertificationCampaignRun { get; private set; }

    [JsonIgnore]
    public SysUser? VerifiedBySysUser { get; private set; }

    [JsonIgnore]
    public ICollection<CertificationItem>? Items { get; private set; }

    [JsonIgnore]
    public ICollection<CertificationCampaignEvent>? Events { get; private set; }

    [JsonIgnore]
    public ICollection<CertificationEvidencePackage>? EvidencePackages { get; private set; }
}
