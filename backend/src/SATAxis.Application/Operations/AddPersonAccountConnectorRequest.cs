namespace SATAxis.Application.Operations;

public sealed record AddPersonAccountConnectorRequest(
    Guid ConnectorId,
    string Reason
);
