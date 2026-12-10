using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Evidencia técnica de solicitud, resultado y verificación de un intento de cambio en una plataforma.
/// </summary>
public sealed class PlatformAccessChangeEvidence : BaseEntity
{
    /// <summary>
    /// Identificador opcional asociado a ExecutionQueueItem.
    /// </summary>
    public long? ExecutionQueueItemId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a AccessRemediationTask.
    /// </summary>
    public long? AccessRemediationTaskId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Connector.
    /// </summary>
    public long? ConnectorId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Person.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Account.
    /// </summary>
    public long? AccountId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Role.
    /// </summary>
    public long? TechnicalRoleId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a TechnicalPermission.
    /// </summary>
    public long? TechnicalPermissionId { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Operati.
    /// </summary>
    public string Operation { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a Platform.
    /// </summary>
    public string PlatformType { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Target.
    /// </summary>
    public string Target { get; set; } = string.Empty;
    /// <summary>
    /// Huella de integridad asociada a Command.
    /// </summary>
    public string CommandHash { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de Request.
    /// </summary>
    public string RequestJson { get; set; } = "{}";
    /// <summary>
    /// Representación JSON de Result.
    /// </summary>
    public string ResultJson { get; set; } = "{}";
    /// <summary>
    /// Representación JSON de Verification.
    /// </summary>
    public string VerificationJson { get; set; } = "{}";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Pending";
    /// <summary>
    /// Fecha y hora asociada a Started.
    /// </summary>
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora asociada a Finished.
    /// </summary>
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>
    /// Valor almacenado en Error.
    /// </summary>
    public string Error { get; set; } = string.Empty;

    [JsonIgnore]
    public ExecutionQueueItem? ExecutionQueueItem { get; private set; }

    [JsonIgnore]
    public AccessRemediationTask? AccessRemediationTask { get; private set; }

    [JsonIgnore]
    public Connector? Connector { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }

    [JsonIgnore]
    public Account? Account { get; private set; }

    [JsonIgnore]
    public TechnicalRole? TechnicalRole { get; private set; }

    [JsonIgnore]
    public TechnicalPermission? TechnicalPermission { get; private set; }
}
