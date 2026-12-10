namespace SATAxis.Application.AccountDiscovery;

public sealed record MainAccountPendingChange(Guid TaskId, string Summary, string Reason,
    Guid? ProposedAccountId, string? ProposedUsername, bool? ProposedIsMainAccount);
