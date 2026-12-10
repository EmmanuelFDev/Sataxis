using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationQueryOperationSnapshot(
    string OperationType,
    long ConnectorId,
    string ConnectorCode,
    string ConnectorName,
    string ExecutionMode,
    string ConfigurationSource,
    string TargetScope,
    int TimeoutSeconds,
    int MaxRetries,
    string IdempotencyMode,
    string CommandTemplateHash
)
{
    public Guid? AccessMechanismId { get; init; }
    public string Action { get; init; } = "";
    public string AccessRight { get; init; } = "";
    public string AccessDefinitionFingerprint { get; init; } = "";
}
