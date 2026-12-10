using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Ejecución concreta de sincronización o extracción de un conector.
/// </summary>
public sealed class ConnectorRun : PublicEntity
{
    /// <summary>
    /// Valor almacenado en RunNumber.
    /// </summary>
    public string RunNumber { get; set; } = string.Empty;
    /// <summary>
    /// Identificador asociado a Connector.
    /// </summary>
    public long ConnectorId { get; set; }
    /// <summary>
    /// Conexión técnica exacta utilizada por la ejecución.
    /// </summary>
    public long TechnicalConnectionId { get; set; }
    /// <summary>
    /// Plataforma de la conexión al registrar la ejecución. Contexto histórico fijo;
    /// no se modifica si después cambia el contenedor de la conexión.
    /// </summary>
    public long TechnicalPlatformId { get; init; }
    public string TechnicalConnectionType { get; set; } = string.Empty;
    public string ConnectionConfigurationFingerprint { get; set; } = string.Empty;
    public string OperationalConfigurationFingerprint { get; set; } = string.Empty;
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = ConnectorRunStatuses.Pending;
    /// <summary>
    /// Valor almacenado en TriggeredBy.
    /// </summary>
    public string TriggeredBy { get; set; } = "Manual";
    /// <summary>
    /// Valor almacenado en DryRun.
    /// </summary>
    public bool DryRun { get; set; } = true;
    /// <summary>
    /// Fecha y hora asociada a Started.
    /// </summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora asociada a Finished.
    /// </summary>
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>
    /// Valor almacenado en RecordsRead.
    /// </summary>
    public int RecordsRead { get; set; }
    /// <summary>
    /// Valor almacenado en RecordsNormalized.
    /// </summary>
    public int RecordsNormalized { get; set; }
    /// <summary>
    /// Cantidad asociada a Error.
    /// </summary>
    public int ErrorCount { get; set; }
    /// <summary>
    /// Cantidad asociada a Warning.
    /// </summary>
    public int WarningCount { get; set; }
    /// <summary>
    /// Valor almacenado en Summary.
    /// </summary>
    public string Summary { get; set; } = string.Empty;

    [JsonIgnore]
    public Connector? Connector { get; private set; }

    [JsonIgnore]
    public TechnicalConnection? TechnicalConnection { get; private set; }

    [JsonIgnore]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore]
    public ICollection<ConnectorRunLog>? Logs { get; private set; }

    [JsonIgnore]
    public ICollection<ConnectorRawSnapshot>? RawSnapshots { get; private set; }

    [JsonIgnore]
    public ICollection<DetectedIdentity>? DetectedIdentities { get; private set; }

    [JsonIgnore]
    public ICollection<DetectedAccount>? DetectedAccounts { get; private set; }

    [JsonIgnore]
    public ICollection<DetectedTechnicalAccess>? DetectedTechnicalAccesses { get; private set; }

    [JsonIgnore]
    public ICollection<ConnectorSyncError>? SyncErrors { get; private set; }

    [JsonIgnore]
    public ICollection<ConnectorSyncWarning>? SyncWarnings { get; private set; }

    [JsonIgnore]
    public ICollection<AccessReconciliationRun>? AccessReconciliationRuns { get; private set; }
}
