using SATAxis.Application.Diagnostics;

namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryExecutionView(Guid Id, Guid ConnectorId, string ConnectorName,
    string Status, string Error, AccountPolicyView Policy, string SourceRevision, string ExternalScope,
    string ExternalAccountIdType, IReadOnlyList<AccountDiscoveryCoverage> Coverage, long EnumeratedCount,
    long ComparedCount, long BatchCount, long ElapsedMilliseconds, bool EnumerationComplete,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, Guid? InheritedExecutionId = null)
{
    public ExternalOperationErrorDiagnostic? Diagnostic => Coverage.Select(item => item.Diagnostic).FirstOrDefault(item => item is not null);
}
