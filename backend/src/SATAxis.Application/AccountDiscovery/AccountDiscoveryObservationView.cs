namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryObservationView(Guid Id, byte[] RowVersion, string ExternalAccountId,
    string AccountName, string Status, string Message, string DependencyRevision,
    IReadOnlyList<AccountDiscoveryCandidateView> Candidates, Guid? PersonId, Guid? AccountId,
    IReadOnlyList<AccountOwnershipResolutionView> Resolutions);
