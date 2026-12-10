namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountNamePolicySelection(string Mode = "Global", AccountNamePolicy? Custom = null);
