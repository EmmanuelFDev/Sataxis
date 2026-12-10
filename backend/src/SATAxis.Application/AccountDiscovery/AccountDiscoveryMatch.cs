namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryMatch(EnumeratedAccountIdentity Identity,
    IReadOnlyList<Guid> CandidatePersonIds, string Status, Guid? PersonId, string Message);
