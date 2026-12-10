using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Configuración efectiva de una operación disponible para un Permiso Técnico.
/// </summary>
public sealed class TechnicalPermissionOperation : BaseEntity
{
    /// <summary>
    /// Identificador del Permiso Técnico propietario de la operación.
    /// </summary>
    public long TechnicalPermissionId { get; set; }

    /// <summary>
    /// Tipo canónico de operación.
    /// </summary>
    public string OperationType { get; set; } = string.Empty;

    /// <summary>
    /// Modo que determina si la operación hereda, ejecuta, genera tarea o no está disponible.
    /// </summary>
    public string ExecutionMode { get; set; } = TechnicalPermissionExecutionModes.InheritConnector;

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
    public TechnicalPermission? TechnicalPermission { get; private set; }
}
