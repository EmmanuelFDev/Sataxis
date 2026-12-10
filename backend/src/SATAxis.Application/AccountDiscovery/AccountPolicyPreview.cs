namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountPolicyPreview(
    Guid PersonId, AccountNamePolicy Policy, AccountNamePattern? Pattern,
    MainAccountSource? MainAccount, IReadOnlyList<int> MatchingAccountIndices,
    string? ErrorCode, string? Error, DateTimeOffset EvaluatedAt);
