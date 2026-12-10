using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record ConnectorOperationConfigurationModel(
    [property: JsonIgnore] long? InternalId,
    string OperationType,
    string ExecutionMode,
    string? CommandTemplate,
    int TimeoutSeconds,
    int MaxRetries,
    string IdempotencyMode,
    string Status,
    bool SupportsCommandTemplate,
    string ExecutorKind,
    string Source
);
