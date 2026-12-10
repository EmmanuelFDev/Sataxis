namespace SATAxis.Application.Operations;

public sealed record AccountViewConnectorGroup(
    Guid ConnectorId,
    string ConnectorName,
    string ConnectorCode,
    IReadOnlyList<AccountViewApplication> Targets
);
