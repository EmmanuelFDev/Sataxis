using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Resultado individual de una reconciliación entre acceso esperado y acceso detectado.
/// Puede representar una coincidencia o una diferencia que requiera análisis o remediación.
/// </summary>
public sealed class AccessReconciliationResult : BaseEntity
{
    /// <summary>
    /// Ejecución de reconciliación a la que pertenece el resultado.
    /// </summary>
    public long AccessReconciliationRunId { get; set; }
    /// <summary>
    /// Fila de la matriz que aportó el acceso esperado, cuando existe.
    /// </summary>
    public long? SecurityMatrixRowId { get; set; }
    /// <summary>
    /// Evidencia de acceso técnico detectado que participó de la comparación, cuando existe.
    /// </summary>
    public long? DetectedTechnicalAccessId { get; set; }
    /// <summary>
    /// Persona sobre la que se evaluó el acceso.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Cuenta sobre la que se evaluó el acceso.
    /// </summary>
    public long? AccountId { get; set; }
    /// <summary>
    /// Plataforma Técnica a la que pertenece el acceso comparado.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Aplicación a la que pertenece el acceso comparado, cuando corresponde.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Rol Técnico físico gobernado que fue esperado, detectado o correlacionado en el resultado.
    /// </summary>
    public long? TechnicalRoleId { get; set; }
    /// <summary>
    /// Permiso Técnico gobernado que fue esperado, detectado o correlacionado en el resultado.
    /// </summary>
    public long? TechnicalPermissionId { get; set; }
    /// <summary>
    /// Clasificación de la comparación, por ejemplo coincidencia, acceso faltante o acceso excesivo.
    /// </summary>
    public string ResultType { get; set; } = "Match";
    /// <summary>
    /// Severidad asignada al resultado para priorizar su revisión o remediación.
    /// </summary>
    public string Severity { get; set; } = "Low";
    /// <summary>
    /// Explicación del resultado y de la diferencia encontrada entre lo esperado y lo detectado.
    /// </summary>
    public string Details { get; set; } = string.Empty;

    [JsonIgnore]
    public AccessReconciliationRun? AccessReconciliationRun { get; private set; }

    [JsonIgnore]
    public SecurityMatrixRow? SecurityMatrixRow { get; private set; }

    [JsonIgnore]
    public DetectedTechnicalAccess? DetectedTechnicalAccess { get; private set; }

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
}
