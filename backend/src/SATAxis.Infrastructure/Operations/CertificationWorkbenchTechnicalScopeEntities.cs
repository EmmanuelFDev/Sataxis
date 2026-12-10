using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchTechnicalScopeEntities(
    IReadOnlyList<Connector> Connectors,
    IReadOnlyList<BusinessApplication> BusinessApplications,
    IReadOnlyList<TechnicalRole> Roles,
    IReadOnlyList<TechnicalPermission> Permissions
);
