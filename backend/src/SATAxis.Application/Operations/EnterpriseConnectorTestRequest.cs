using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record EnterpriseConnectorTestRequest(
    string ConnectorType,
    string ConfigurationJson = "{}",
    bool ReadOnly = true,
    bool DryRun = true
);
