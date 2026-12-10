namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountPolicyAttributionResult(string Status, Guid? PersonId, IReadOnlyList<Guid> Candidates, string Message);
