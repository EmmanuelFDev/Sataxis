using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchLegacyScopePopulationLoader
{
    private readonly IApplicationDataSession _db;
    private readonly CertificationWorkbenchExpectedAccessResolver _expectedAccessResolver;

    public CertificationWorkbenchLegacyScopePopulationLoader(
        IApplicationDataSession db,
        CertificationWorkbenchExpectedAccessResolver expectedAccessResolver
    )
    {
        _db = db;
        _expectedAccessResolver = expectedAccessResolver;
    }

    public async Task<CertificationWorkbenchLegacyScopePopulation> LoadAsync(
        CertificationWorkbenchResolvedLegacyScopeSelection resolvedSelection,
        IReadOnlyCollection<Account> accounts,
        CancellationToken cancellationToken
    )
    {
        var personIds = resolvedSelection.Persons
            .Select(x => x.Id)
            .Concat(accounts
                .Where(x => x.PersonId.HasValue)
                .Select(x => x.PersonId!.Value))
            .Distinct()
            .ToList();
        var persons = await _db.QueryAll<Person>()
            .Where(x =>
                !x.IsDeleted
                && personIds.Contains(x.Id))
            .OrderBy(x => x.LastName)
            .ThenBy(x => x.FirstName)
            .ToListAsync(cancellationToken);
        var accountIds = accounts
            .Select(x => x.Id)
            .Distinct()
            .ToList();
        var accountTechnicalPlatformIds = accounts
            .Select(x => x.TechnicalPlatformId)
            .Distinct()
            .ToList();
        var businessApplicationIds = await _db.QueryAll<ApplicationConnectorAccountRecipient>()
            .Where(x =>
                !x.IsDeleted
                && accountIds.Contains(x.AccountTechnicalConnection.AccountId))
            .Select(x => x.BusinessApplicationConnector.BusinessApplicationId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var roleIds = await _db.QueryAll<AccountTechnicalRoleAssignment>()
            .Where(x =>
                !x.IsDeleted
                && accountIds.Contains(x.AccountId))
            .Select(x => x.TechnicalRoleId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var permissionIds = await _db.QueryAll<AccountTechnicalPermissionAssignment>()
            .Where(x =>
                !x.IsDeleted
                && accountIds.Contains(x.AccountId))
            .Select(x => x.TechnicalPermissionId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var expectedAccess = await _expectedAccessResolver.ResolveForPeopleAsync(
            personIds,
            cancellationToken
        );

        return new CertificationWorkbenchLegacyScopePopulation(
            personIds,
            persons,
            accountTechnicalPlatformIds,
            businessApplicationIds,
            roleIds
                .Concat(expectedAccess.RoleIds)
                .Distinct()
                .ToList(),
            permissionIds
                .Concat(expectedAccess.PermissionIds)
                .Distinct()
                .ToList()
        );
    }
}
