namespace SATAxis.Application.AccountDiscovery;

public sealed record MainAccountSource(Guid PersonId, Guid? AccountId, string? Username,
    Guid? IdentityRevision, string Status, string? Error, IReadOnlyList<Guid> PendingTaskIds, string? AccountStatus = null)
{
    public bool CanUse => Status == "Available";
    public IReadOnlyList<MainAccountPendingChange> PendingChanges { get; init; } = [];
}
