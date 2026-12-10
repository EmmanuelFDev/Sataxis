namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryPersonInput(Guid PersonId, AccountNamePattern? Pattern,
    string Revision, MainAccountSource? MainAccount = null, string? ErrorCode = null, string? Error = null);
