using SATAxis.Application.Diagnostics;

namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryCoverage(Guid PersonId, Guid ConnectorId, IReadOnlyList<Guid> ApplicationIds,
    string Status, string Message, string PolicySource, int MatchingAccounts, int IncludedAccounts, string PersonName = "")
{
    public ExternalOperationErrorDiagnostic? Diagnostic { get; init; }
}
