namespace SATAxis.Infrastructure.AccountDiscovery;

internal sealed record InitialMainAccountResolution(Guid PersonId, Guid AccountId, string Username,
    Guid PreviousIdentityRevision, Guid IdentityRevision);
