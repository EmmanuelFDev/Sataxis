using SATAxis.Application.Diagnostics;

namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryComparison(long EnumeratedCount, long ComparedCount, long BatchCount,
    bool EnumerationComplete, IReadOnlyList<AccountDiscoveryMatch> Matches,
    IReadOnlyDictionary<Guid, string> PersonErrors, string? Error, long ElapsedMilliseconds)
{
    public IReadOnlyList<string> AbsentTrackedAccountIds { get; init; } = [];
    public ExternalOperationErrorDiagnostic? Diagnostic { get; init; }
}
