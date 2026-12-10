namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountNameEvaluationRequest(
    IReadOnlyList<AccountNamePattern> Patterns,
    IReadOnlyList<string> AccountNames);
