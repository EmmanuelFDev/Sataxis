using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record RunConnectorRequest(
    bool DryRun = true,
    string TriggeredBy = "Manual"
);
