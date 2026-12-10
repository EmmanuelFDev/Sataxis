using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.TechnicalAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutTechnicalRoleOperationRequest
{
    [JsonRequired, Required, RegularExpression("^(Query|Grant|Revoke|Verify|Rollback)$")] public string OperationType { get; init; } = string.Empty;
    [JsonRequired, Required, RegularExpression("^(Inherited|Override|Disabled)$")] public string ConfigurationSource { get; init; } = string.Empty;
    [JsonRequired, RegularExpression("^(Automatic)$")] public string? ExecutionMode { get; init; }
    [JsonRequired, RegularExpression("^(RoleOnly|ContentsOnly|RoleAndContents)$")] public string? TargetScope { get; init; }
    [JsonRequired] public string? CommandTemplate { get; init; }
    [JsonRequired, Range(5, 3600)] public int? TimeoutSeconds { get; init; }
    [JsonRequired, Range(0, 10)] public int? MaxRetries { get; init; }
    [JsonRequired] public string? IdempotencyMode { get; init; }
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("^(Active|Inactive)$")] public string Status { get; init; } = "Active";

    public TechnicalRoleOperationModel ToModel() => new(null, OperationType, ConfigurationSource, ExecutionMode, TargetScope, CommandTemplate,
        TimeoutSeconds, MaxRetries, IdempotencyMode, Status);
    public static bool IsInheritedDefault(PutTechnicalRoleOperationRequest value) =>
        value.ConfigurationSource == "Inherited" && value.Status == "Active"
        && value.ExecutionMode is null && value.TargetScope is null && value.CommandTemplate is null
        && value.TimeoutSeconds is null && value.MaxRetries is null && value.IdempotencyMode is null;
    public static PutTechnicalRoleOperationRequest From(TechnicalRoleOperationModel value) => new()
    {
        OperationType = value.OperationType, ConfigurationSource = value.ConfigurationSource, ExecutionMode = value.ExecutionMode,
        TargetScope = value.TargetScope, CommandTemplate = TechnicalModelUpdateContract.Optional(value.CommandTemplate),
        TimeoutSeconds = value.TimeoutSeconds, MaxRetries = value.MaxRetries,
        IdempotencyMode = value.IdempotencyMode, Status = value.Status
    };
}
