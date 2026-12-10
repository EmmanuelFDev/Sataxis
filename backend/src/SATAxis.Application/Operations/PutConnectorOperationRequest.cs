using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutConnectorOperationRequest
{
    [JsonRequired, Required, RegularExpression("Query|Grant|Revoke|Verify|Rollback")] public string OperationType { get; init; } = "";
    [JsonRequired, Required, RegularExpression("Automatic|Unavailable", ErrorMessage = "El modo debe ser Automático o No disponible.")] public string ExecutionMode { get; init; } = "";
    [JsonRequired, MaxLength(32000)] public string? CommandTemplate { get; init; }
    [JsonRequired, Range(5, 3600)] public int TimeoutSeconds { get; init; }
    [JsonRequired, Range(0, 10)] public int MaxRetries { get; init; }
    [JsonRequired, Required, MaxLength(64)] public string IdempotencyMode { get; init; } = "";
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("Active|Inactive")] public string Status { get; init; } = "";

    public static PutConnectorOperationRequest From(ConnectorOperationConfigurationModel model) => new()
    {
        OperationType = model.OperationType, ExecutionMode = model.ExecutionMode, CommandTemplate = model.CommandTemplate,
        TimeoutSeconds = model.TimeoutSeconds, MaxRetries = model.MaxRetries, IdempotencyMode = model.IdempotencyMode, Status = model.Status
    };

    public ConnectorOperationConfigurationModel ToModel() => new(null, OperationType, ExecutionMode, CommandTemplate,
        TimeoutSeconds, MaxRetries, IdempotencyMode, Status, false, "", "");
}
