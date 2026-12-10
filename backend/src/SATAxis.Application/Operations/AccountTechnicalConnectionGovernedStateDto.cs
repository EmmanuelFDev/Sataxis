namespace SATAxis.Application.Operations;

public sealed record AccountTechnicalConnectionGovernedStateDto(
    Guid TechnicalConnectionId,
    string TechnicalConnectionCode,
    string TechnicalConnectionName,
    Guid ConnectorId,
    string ConnectorName,
    string? ExternalAccountId,
    string? ExternalAccountIdType,
    string? ExternalScope,
    string? ObservedAccountName,
    string? ObservedStatus,
    string ResolutionStatus,
    string Source,
    DateTimeOffset? LastReconciledAt,
    string? LastOperationStatus,
    bool IsDeleted,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations
);
