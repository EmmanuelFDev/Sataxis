using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchLegacyScopePopulation(
    IReadOnlyList<long> PersonIds,
    IReadOnlyList<Person> Persons,
    IReadOnlyList<long> AccountTechnicalPlatformIds,
    IReadOnlyList<long> BusinessApplicationIds,
    IReadOnlyList<long> RoleIds,
    IReadOnlyList<long> PermissionIds
);
