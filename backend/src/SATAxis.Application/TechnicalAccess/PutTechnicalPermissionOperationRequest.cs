using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.TechnicalAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutTechnicalPermissionOperationRequest
{
    [JsonRequired, Required, RegularExpression("^(Query|Grant|Revoke|Verify|Rollback)$")] public string OperationType { get; init; } = string.Empty;
    [JsonRequired, Required, RegularExpression("^(InheritConnector|Automatic|Unavailable)$")] public string? ExecutionMode { get; init; }
    [JsonRequired] public string? CommandTemplate { get; init; }
    [JsonRequired, Range(5, 3600)] public int? TimeoutSeconds { get; init; }
    [JsonRequired, Range(0, 10)] public int? MaxRetries { get; init; }
    [JsonRequired] public string? IdempotencyMode { get; init; }
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("^(Active|Inactive)$")] public string Status { get; init; } = "Active";

    public TechnicalPermissionOperationModel ToModel() => new(null, OperationType, ExecutionMode!, CommandTemplate,
        TimeoutSeconds, MaxRetries, IdempotencyMode, Status);
    public static PutTechnicalPermissionOperationRequest From(TechnicalPermissionOperationModel value) => new()
    {
        OperationType = value.OperationType, ExecutionMode = value.ExecutionMode,
        CommandTemplate = TechnicalModelUpdateContract.Optional(value.CommandTemplate),
        TimeoutSeconds = value.TimeoutSeconds, MaxRetries = value.MaxRetries,
        IdempotencyMode = value.IdempotencyMode, Status = value.Status
    };
}
