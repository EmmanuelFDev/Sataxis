namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchExpectedAccessIds(
    HashSet<long> RoleIds,
    HashSet<long> PermissionIds
);
