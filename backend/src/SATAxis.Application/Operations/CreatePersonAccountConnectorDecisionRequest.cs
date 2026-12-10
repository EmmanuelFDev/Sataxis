using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreatePersonAccountConnectorDecisionRequest(
    Guid ConnectorId,
    string Action,
    Guid? AccountId = null,
    byte[]? RowVersion = null
);
