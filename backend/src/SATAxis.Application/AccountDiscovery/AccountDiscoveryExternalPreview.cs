using SATAxis.Application.Diagnostics;

namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryExternalPreview(AccountPolicyView Policy, AccountDiscoveryPersonInput? PersonInput,
    long EnumeratedCount, long ComparedCount, long ElapsedMilliseconds, bool EnumerationComplete,
    int TotalMatches, IReadOnlyList<AccountDiscoveryMatch> Matches, string? Error, DateTimeOffset EvaluatedAt)
{
    public ExternalOperationErrorDiagnostic? Diagnostic { get; init; }
}
