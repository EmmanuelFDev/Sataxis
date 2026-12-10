namespace SATAxis.Application.Operations;

public sealed record AccountGovernedDetailStateDto(
    AccountResponse Account,
    IReadOnlyList<AccountTechnicalConnectionGovernedStateDto> TechnicalConnections
);
