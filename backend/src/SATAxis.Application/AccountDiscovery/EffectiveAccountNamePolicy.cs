namespace SATAxis.Application.AccountDiscovery;

public sealed record EffectiveAccountNamePolicy(string Source, AccountNamePolicy? Policy, string Fingerprint)
{
    public bool InfersAccounts => Policy is not null;
}
