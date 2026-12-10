namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryValidation(IReadOnlyList<AccountDiscoveryCoverage> Coverage,
    IReadOnlyDictionary<long, IReadOnlySet<long>> InvalidAccountIdsByConnector)
{
    public IReadOnlyDictionary<long, IReadOnlySet<Guid>> EmptyAuthoritativeAccountSources { get; init; }
        = new Dictionary<long, IReadOnlySet<Guid>>();

    public IReadOnlySet<long> InvalidAccountIds => InvalidAccountIdsByConnector.Values.SelectMany(x => x).ToHashSet();
    public bool IsInvalid(long accountId, long connectorId)
        => InvalidAccountIdsByConnector.TryGetValue(connectorId, out var accounts) && accounts.Contains(accountId);
}
