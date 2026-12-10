namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountOwnershipResolutionView(Guid Id, Guid PersonId, Guid DecidedByUserId,
    string DecidedByUsername, DateTimeOffset DecidedAt, string Reason, string DependencyRevision, string CurrentPersonName);
