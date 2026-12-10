namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryPreparation(IReadOnlyList<long> AccountIds,
    IReadOnlyList<AccountDiscoveryCoverage> Coverage, IReadOnlyList<Guid> ExecutionIds);
