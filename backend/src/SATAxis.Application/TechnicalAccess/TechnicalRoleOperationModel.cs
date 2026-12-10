using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalRoleOperationModel(
    [property: JsonIgnore] long? InternalId,
    string OperationType,
    string ConfigurationSource,
    string? ExecutionMode,
    string? TargetScope,
    string? CommandTemplate,
    int? TimeoutSeconds,
    int? MaxRetries,
    string? IdempotencyMode,
    string Status,
    string? EffectiveExecutionMode = null,
    string? EffectiveTargetScope = null,
    string? EffectiveCommandTemplate = null,
    int? EffectiveTimeoutSeconds = null,
    int? EffectiveMaxRetries = null,
    string? EffectiveIdempotencyMode = null,
    string? EffectiveSource = null,
    bool SupportsCommandTemplate = true,
    string? ExecutorKind = null
);
