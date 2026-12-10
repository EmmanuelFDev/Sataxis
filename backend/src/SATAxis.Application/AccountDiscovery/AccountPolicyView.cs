namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountPolicyView(
    Guid? ConnectorId, string Mode, string Source, AccountNamePolicy? Policy,
    string Revision, IReadOnlyList<string> RequiredVariables, string CoverageMessage);
