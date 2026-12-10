namespace SATAxis.Infrastructure.Services;

internal sealed record ExternalDirectoryState(
    Guid? ConnectionId,
    bool Enabled,
    string SearchBaseDn,
    bool ResolveGroups,
    bool AutoProvisionUsers,
    string SessionRevision);
