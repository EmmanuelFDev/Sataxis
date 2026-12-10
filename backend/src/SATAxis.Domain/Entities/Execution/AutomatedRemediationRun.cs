using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Intento automático de aplicar una tarea de remediación mediante un conector.
/// </summary>
public sealed class AutomatedRemediationRun : PublicEntity
{
    /// <summary>
    /// Tarea de remediación cuya operación se intentó ejecutar.
    /// </summary>
    public long AccessRemediationTaskId { get; set; }
    /// <summary>
    /// Conector usado para preparar o ejecutar la operación.
    /// </summary>
    public long? ConnectorId { get; set; }
    /// <summary>
    /// Indica que la ejecución fue una simulación sin cambios reales.
    /// </summary>
    public bool IsDryRun { get; set; } = true;
    /// <summary>
    /// Operación funcional solicitada al conector.
    /// </summary>
    public string Operation { get; set; } = string.Empty;
    /// <summary>
    /// Datos de entrada enviados para preparar o ejecutar la operación.
    /// </summary>
    public string RequestPayloadJson { get; set; } = "{}";
    /// <summary>
    /// Estado técnico del intento de remediación.
    /// </summary>
    public string Status { get; set; } = "Pending";
    /// <summary>
    /// Momento en que se solicitó la ejecución.
    /// </summary>
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Momento en que terminó el intento de ejecución.
    /// </summary>
    public DateTimeOffset? ExecutedAt { get; set; }
    /// <summary>
    /// Resultado técnico devuelto por el conector en formato JSON.
    /// </summary>
    public string ResultJson { get; set; } = "{}";
    /// <summary>
    /// Mensaje de error cuando la operación no pudo completarse.
    /// </summary>
    public string ErrorMessage { get; set; } = string.Empty;

    [JsonIgnore]
    public AccessRemediationTask? AccessRemediationTask { get; private set; }

    [JsonIgnore]
    public Connector? Connector { get; private set; }
}
