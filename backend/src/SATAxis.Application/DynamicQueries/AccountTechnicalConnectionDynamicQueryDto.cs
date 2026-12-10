namespace SATAxis.Application.DynamicQueries;

public sealed class AccountTechnicalConnectionDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid AccountId { get; init; }
    public Guid TechnicalConnectionId { get; init; }
    public Guid ConnectorId { get; init; }
    public string? ExternalAccountId { get; init; }
    public string? ExternalAccountIdType { get; init; }
    public string? ExternalScope { get; init; }
    public string? ObservedAccountName { get; init; }
    public string? ObservedStatus { get; init; }
    public string ResolutionStatus { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public DateTimeOffset? DiscoveredAt { get; init; }
    public DateTimeOffset? LastReconciledAt { get; init; }
    public string? LastOperationStatus { get; init; }
    public AccountDynamicQueryDto? Account { get; init; }
    public TechnicalConnectionDynamicQueryDto? TechnicalConnection { get; init; }
    public ConnectorDynamicQueryDto? Connector { get; init; }
    public IReadOnlyCollection<ApplicationConnectorAccountRecipientDynamicQueryDto>? AccountRecipients { get; init; }
}
