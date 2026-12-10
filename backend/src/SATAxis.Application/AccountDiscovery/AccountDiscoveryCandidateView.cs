namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryCandidateView(Guid PersonId, string CurrentPersonName,
    AccountDiscoveryPersonInput FrozenInput);
