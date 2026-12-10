using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchScopeEntities(
    IReadOnlyList<Person> Persons,
    IReadOnlyList<Account> Accounts,
    IReadOnlyList<Connector> Connectors,
    IReadOnlyList<BusinessApplication> BusinessApplications,
    IReadOnlyList<TechnicalRole> Roles,
    IReadOnlyList<TechnicalPermission> Permissions
);
