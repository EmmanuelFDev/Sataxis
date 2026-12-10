using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Mensaje de diagnóstico producido durante una ejecución de conector.
/// </summary>
public sealed class ConnectorRunLog : BaseEntity
{
    /// <summary>
    /// Identificador asociado a ConnectorRun.
    /// </summary>
    public long ConnectorRunId { get; set; }
    /// <summary>
    /// Valor almacenado en Timestamp.
    /// </summary>
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Valor almacenado en Level.
    /// </summary>
    public string Level { get; set; } = "Information";
    /// <summary>
    /// Valor almacenado en Message.
    /// </summary>
    public string Message { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de Details.
    /// </summary>
    public string DetailsJson { get; set; } = "{}";

    [JsonIgnore]
    public ConnectorRun? ConnectorRun { get; private set; }
}
