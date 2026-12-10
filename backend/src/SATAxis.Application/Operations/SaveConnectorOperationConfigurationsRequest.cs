using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record SaveConnectorOperationConfigurationsRequest(
    IReadOnlyList<ConnectorOperationConfigurationModel>? Operations,
    string? Reason = null,
    [property: JsonIgnore] SATAxis.Application.Common.UpdateIntent? UpdateIntent = null,
    [property: JsonIgnore] string? BaseRowVersion = null,
    [property: JsonIgnore] bool ReasonRequired = false
);
