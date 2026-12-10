using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchResolvedLegacyScopeSelection(
    TechnicalPlatform? TechnicalPlatform,
    BusinessApplication? BusinessApplication,
    OrganizationUnit? OrganizationUnit,
    Position? Position,
    LaborRole? LaborRole,
    Account? Account,
    TechnicalRole? TechnicalRole,
    TechnicalPermission? TechnicalPermission,
    IReadOnlyList<Person> Persons
);
