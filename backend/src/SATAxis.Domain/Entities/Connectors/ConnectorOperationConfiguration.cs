using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Valores predeterminados de una operación para una instancia de Conector.
/// </summary>
public sealed class ConnectorOperationConfiguration : BaseEntity
{
    public long ConnectorId { get; set; }
    public string OperationType { get; set; } = string.Empty;
    public string ExecutionMode { get; set; } = TechnicalPermissionExecutionModes.Unavailable;
    public string? CommandTemplate { get; set; }
    public int TimeoutSeconds { get; set; } = 60;
    public int MaxRetries { get; set; } = 1;
    public string IdempotencyMode { get; set; } = "Executor";
    public string Status { get; set; } = "Active";

    [JsonIgnore]
    public Connector? Connector { get; private set; }
}
