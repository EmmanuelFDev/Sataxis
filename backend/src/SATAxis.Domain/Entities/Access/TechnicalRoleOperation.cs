using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Configuración de una operación disponible para un Rol Técnico ejecutable.
/// </summary>
public sealed class TechnicalRoleOperation : BaseEntity
{
    /// <summary>
    /// Identificador del Rol Técnico propietario de la operación.
    /// </summary>
    public long TechnicalRoleId { get; set; }

    /// <summary>
    /// Tipo canónico de operación.
    /// </summary>
    public string OperationType { get; set; } = string.Empty;

    /// <summary>
    /// Fuente que determina si la configuración se hereda, se reemplaza o se deshabilita.
    /// </summary>
    public string ConfigurationSource { get; set; } = TechnicalRoleOperationConfigurationSources.Inherited;

    /// <summary>
    /// Modo de ejecución explícito. Sólo se informa cuando la fuente es Override.
    /// </summary>
    public string? ExecutionMode { get; set; }

    /// <summary>
    /// Alcance opcional que reemplaza el alcance predeterminado del Rol Técnico.
    /// </summary>
    public string? TargetScope { get; set; }

    /// <summary>
    /// Plantilla específica opcional que reemplaza el valor predeterminado del Conector.
    /// </summary>
    public string? CommandTemplate { get; set; }

    /// <summary>
    /// Timeout específico opcional expresado en segundos.
    /// </summary>
    public int? TimeoutSeconds { get; set; }

    /// <summary>
    /// Cantidad máxima opcional de reintentos seguros.
    /// </summary>
    public int? MaxRetries { get; set; }

    /// <summary>
    /// Estrategia controlada de idempotencia aplicable a la operación.
    /// </summary>
    public string? IdempotencyMode { get; set; }

    /// <summary>
    /// Estado funcional de la configuración.
    /// </summary>
    public string Status { get; set; } = "Active";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? TechnicalRole { get; private set; }
}
