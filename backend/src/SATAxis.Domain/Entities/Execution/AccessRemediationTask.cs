using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Tarea controlada para corregir un acceso, desvío o violación.
/// </summary>
public sealed class AccessRemediationTask : PublicEntity
{
    /// <summary>Ciclo de operación para correlacionar avisos; se renueva al redefinir o reabrir la tarea.</summary>
    [JsonIgnore]
    public Guid NotificationCycleId { get; set; } = Guid.NewGuid();

    /// <summary>Definición resuelta por la operación; se consume al crear el flujo persistido en el mismo guardado.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped, JsonIgnore]
    public List<ApprovalLevelDefinition>? ApprovalLevelsForNewWorkflow { get; set; }
    /// <summary>Origen interno usado para congelar el solicitante del flujo, sin cambiar el autor de ejecución.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped, JsonIgnore]
    public long? ApprovalOriginExecutionQueueItemId { get; set; }
    /// <summary>
    /// Número funcional único usado para identificar y auditar la tarea.
    /// </summary>
    public string TaskNumber { get; set; } = string.Empty;
    /// <summary>
    /// Desvío de acceso que debe corregirse, cuando corresponde.
    /// </summary>
    public long? AccessDeviationId { get; set; }
    /// <summary>
    /// Campaña de certificación que originó la tarea, cuando corresponde.
    /// </summary>
    public long? CertificationCampaignId { get; set; }
    /// <summary>
    /// Ítem de certificación que originó la tarea, cuando corresponde.
    /// </summary>
    public long? CertificationItemId { get; set; }
    /// <summary>
    /// Tipo de remediación prevista para regularizar el acceso.
    /// </summary>
    public string RemediationType { get; set; } = "ManualRevoke";
    /// <summary>
    /// Acción funcional recomendada para resolver el hallazgo.
    /// </summary>
    public string RecommendedAction { get; set; } = string.Empty;
    /// <summary>
    /// Plataforma Técnica donde debe aplicarse la remediación.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Aplicación de negocio afectada, cuando corresponde.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Persona cuyo acceso debe regularizarse, cuando fue identificada.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Cuenta sobre la cual debe aplicarse el cambio, cuando corresponde.
    /// </summary>
    public long? AccountId { get; set; }
    /// <summary>
    /// Relación Cuenta-Aplicación que originó la tarea gobernada.
    /// </summary>
    public long? ApplicationConnectorAccountRecipientId { get; set; }
    /// <summary>
    /// Conector exacto que debe resolver y ejecutar la operación.
    /// </summary>
    public long? ConnectorId { get; set; }
    /// <summary>
    /// Relación Cuenta-Conector exacta cuya identidad externa se utilizará.
    /// </summary>
    public long? AccountTechnicalConnectionId { get; set; }
    /// <summary>
    /// Rol técnico involucrado en la remediación, cuando corresponde.
    /// </summary>
    public long? TechnicalRoleId { get; set; }
    /// <summary>
    /// Permiso técnico involucrado en la remediación, cuando corresponde.
    /// </summary>
    public long? TechnicalPermissionId { get; set; }
    /// <summary>
    /// Huella de la configuración operativa efectiva que quedó sometida a aprobación.
    /// </summary>
    public string EffectiveOperationHash { get; set; } = string.Empty;
    /// <summary>
    /// Metadatos sin secretos de la configuración operativa efectiva aprobada.
    /// </summary>
    public string EffectiveOperationSnapshotJson { get; set; } = "{}";

    [JsonIgnore]
    public string ChangeReferenceNamesJson { get; set; } = "{}";
    /// <summary>
    /// Copia inmutable de las fuentes justificantes consideradas al crear la tarea.
    /// </summary>
    public string AssignmentSourcesSnapshotJson { get; set; } = "[]";
    /// <summary>
    /// Nombre de la política más específica que participa en el gobierno efectivo.
    /// </summary>
    public string EffectiveGovernancePolicyName { get; set; } = string.Empty;
    /// <summary>
    /// Identificadores de las políticas acumuladas al crear la tarea.
    /// </summary>
    public string GovernancePolicyIds { get; set; } = string.Empty;
    /// <summary>
    /// Indica que la tarea debe tener una justificación antes de ejecutarse.
    /// </summary>
    public bool RequiresJustification { get; set; }
    /// <summary>
    /// Justificación funcional del cambio de acceso.
    /// </summary>
    public string Justification { get; set; } = string.Empty;
    /// <summary>Procedencia y requisitos conservados del Motivo de esta operación.</summary>
    public string OperationReasonContextJson { get; set; } = "{}";
    /// <summary>
    /// Cantidad de aprobaciones distintas requeridas por la política efectiva.
    /// </summary>
    public int RequiredApprovalCount { get; set; }
    /// <summary>
    /// Regla de autoaprobación vigente al crear la solicitud; no cambia al editar la política.
    /// </summary>
    public bool AllowRequesterSelfApproval { get; set; }
    /// <summary>
    /// Cantidad de aprobaciones distintas registradas para la tarea.
    /// </summary>
    public int ApprovalCount { get; set; }
    /// <summary>
    /// Indica que la tarea debe conservar evidencia de su resultado.
    /// </summary>
    public bool RequiresEvidence { get; set; }
    /// <summary>
    /// Estado del ciclo controlado de aprobación, ejecución y verificación.
    /// </summary>
    public string Status { get; set; } = AccessRemediationStatuses.Created;
    /// <summary>
    /// Usuario del Sistema responsable de gestionar la tarea.
    /// </summary>
    public long? ResponsibleSysUserId { get; set; }
    /// <summary>
    /// Identificador opcional del Usuario del Sistema que verificó la remediación.
    /// </summary>
    public long? VerifierSysUserId { get; set; }
    /// <summary>
    /// Fecha límite acordada para completar la tarea.
    /// </summary>
    public DateTimeOffset? DueDate { get; set; }
    /// <summary>
    /// Momento en que se ejecutó la acción de remediación.
    /// </summary>
    public DateTimeOffset? ExecutedAt { get; set; }
    /// <summary>
    /// Momento en que se verificó el resultado de la remediación.
    /// </summary>
    public DateTimeOffset? VerifiedAt { get; set; }
    /// <summary>
    /// Resumen funcional del resultado obtenido.
    /// </summary>
    public string ResultSummary { get; set; } = string.Empty;
    /// <summary>
    /// Referencia principal a la evidencia externa o documental del resultado.
    /// </summary>
    public string EvidenceReference { get; set; } = string.Empty;
    /// <summary>
    /// Comentarios operativos asociados a la tarea.
    /// </summary>
    public string Comment { get; set; } = string.Empty;
    /// <summary>
    /// Mensaje del último error de ejecución o verificación.
    /// </summary>
    public string ErrorMessage { get; set; } = string.Empty;
    /// <summary>
    /// Indica si la tarea puede procesarse mediante automatización.
    /// </summary>
    public bool IsAutomatic { get; set; }
    /// <summary>
    /// Indica que sólo se permite simular la operación, sin modificar la plataforma.
    /// </summary>
    public bool IsDryRunOnly { get; set; } = true;
    /// <summary>
    /// Decisión persistida del modo de despacho al alcanzar las precondiciones de ejecución.
    /// </summary>
    public string WorkerDispatchMetadataJson { get; set; } = "{}";

    [JsonIgnore]
    public AccessDeviation? AccessDeviation { get; private set; }

    [JsonIgnore]
    public CertificationCampaign? CertificationCampaign { get; private set; }

    [JsonIgnore]
    public CertificationItem? CertificationItem { get; private set; }

    [JsonIgnore]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }

    [JsonIgnore]
    public Account? Account { get; private set; }

    [JsonIgnore]
    public ApplicationConnectorAccountRecipient? ApplicationConnectorAccountRecipient { get; private set; }

    [JsonIgnore]
    public Connector? Connector { get; private set; }

    [JsonIgnore]
    public AccountTechnicalConnection? AccountTechnicalConnection { get; private set; }

    [JsonIgnore]
    public TechnicalRole? TechnicalRole { get; private set; }

    [JsonIgnore]
    public TechnicalPermission? TechnicalPermission { get; private set; }

    [JsonIgnore]
    public SysUser? ResponsibleSysUser { get; private set; }

    [JsonIgnore]
    public SysUser? VerifierSysUser { get; private set; }

    [JsonIgnore]
    public ICollection<AccessRemediationApproval>? Approvals { get; private set; }

    [JsonIgnore]
    public ICollection<AccessRemediationEvidence>? Evidence { get; private set; }

    [JsonIgnore]
    public ICollection<AutomatedRemediationRun>? AutomatedRuns { get; private set; }
}
