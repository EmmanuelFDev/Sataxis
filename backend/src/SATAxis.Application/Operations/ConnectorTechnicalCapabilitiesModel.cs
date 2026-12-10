using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record ConnectorTechnicalCapabilitiesModel(
    string ConnectorType,
    string ExecutorKind,
    bool HasProductiveExecutor,
    bool SupportsCommandTemplate,
    IReadOnlyList<string> SupportedActions,
    IReadOnlyList<string> SupportedOperations,
    IReadOnlyList<string>? SupportedTargetKinds = null
)
{
    public IReadOnlyList<ConnectorAccessMechanismConfiguration> Mechanisms { get; init; } = [];
    public string AccountSource { get; init; } = "Native";
    public IReadOnlyList<ConnectorOperationConfigurationModel> OperationDefaults { get; init; } = [];
}
