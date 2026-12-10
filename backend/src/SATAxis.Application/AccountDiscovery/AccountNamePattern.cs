namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountNamePattern(
    IReadOnlyList<AccountNamePatternPart> Parts,
    bool CaseSensitive,
    IReadOnlyDictionary<string, string> Inputs);
