namespace SATAxis.Application.Operations;

public sealed record ApplicationConnectorAccountRecipientConnectorIdentityItem(
    Guid ConnectorId,
    string ConnectorCode,
    string ConnectorName,
    string ConnectorType,
    string? ExternalAccountId,
    string? ExternalAccountIdType,
    string? ExternalAccountScope,
    string? ObservedAccountName,
    string? ObservedStatus,
    string ResolutionStatus,
    string Source,
    DateTimeOffset? LastReconciledAt,
    string? LastOperationStatus
);
