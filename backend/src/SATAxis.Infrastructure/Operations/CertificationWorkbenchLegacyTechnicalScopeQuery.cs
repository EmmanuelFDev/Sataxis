using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchLegacyTechnicalScopeQuery(
    bool IsIdentityDerivedScope,
    bool IsPersonScope,
    BusinessApplication? BusinessApplication,
    TechnicalPlatform? TechnicalPlatform,
    TechnicalRole? SelectedRole,
    TechnicalPermission? SelectedPermission,
    IReadOnlyCollection<Guid> ConnectorPublicIds,
    IReadOnlyCollection<long> AccountTechnicalPlatformIds,
    IReadOnlyCollection<long> BusinessApplicationIds,
    IReadOnlyCollection<long> RoleIds,
    IReadOnlyCollection<long> PermissionIds
);
