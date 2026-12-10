using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Falla bloqueante detectada al sincronizar o normalizar datos.
/// </summary>
public sealed class ConnectorSyncError : BaseEntity
{
    /// <summary>
    /// Identificador asociado a ConnectorRun.
    /// </summary>
    public long ConnectorRunId { get; set; }
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Message.
    /// </summary>
    public string Message { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en RecordReference.
    /// </summary>
    public string RecordReference { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de Details.
    /// </summary>
    public string DetailsJson { get; set; } = "{}";

    [JsonIgnore]
    public ConnectorRun? ConnectorRun { get; private set; }
}
