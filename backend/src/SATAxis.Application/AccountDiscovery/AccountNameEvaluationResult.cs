namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountNameEvaluationResult(
    int PatternIndex,
    IReadOnlyList<int> MatchingAccountIndices,
    string? ErrorCode = null,
    string? Error = null);
