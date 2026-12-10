using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Captura sin normalizar obtenida desde un sistema fuente.
/// </summary>
public sealed class ConnectorRawSnapshot : BaseEntity
{
    /// <summary>
    /// Identificador asociado a ConnectorRun.
    /// </summary>
    public long ConnectorRunId { get; set; }
    /// <summary>
    /// Tipo asociado a Source.
    /// </summary>
    public string SourceType { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de Content.
    /// </summary>
    public string ContentJson { get; set; } = "{}";
    /// <summary>
    /// Indica si la entidad tiene h.
    /// </summary>
    public string Hash { get; set; } = string.Empty;
    /// <summary>
    /// Cantidad asociada a Record.
    /// </summary>
    public int RecordCount { get; set; }

    [JsonIgnore]
    public ConnectorRun? ConnectorRun { get; private set; }
}
