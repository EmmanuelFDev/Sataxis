using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalPermissionOperationModel(
    [property: JsonIgnore] long? InternalId,
    string OperationType,
    string ExecutionMode,
    string? CommandTemplate,
    int? TimeoutSeconds,
    int? MaxRetries,
    string? IdempotencyMode,
    string Status,
    string? EffectiveExecutionMode = null,
    string? EffectiveCommandTemplate = null,
    int? EffectiveTimeoutSeconds = null,
    int? EffectiveMaxRetries = null,
    string? EffectiveIdempotencyMode = null,
    string? EffectiveSource = null,
    bool SupportsCommandTemplate = true,
    string? ExecutorKind = null
);
