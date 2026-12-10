using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchLegacyAccountScopeLoader
{
    private readonly IApplicationDataSession _db;
    private readonly IAgileGovernanceStore _agile;
    private readonly CertificationWorkbenchExpectedAccessResolver _expectedAccessResolver;
    private readonly CertificationWorkbenchOrganizationalPopulationResolver _organizationalPopulationResolver;

    public CertificationWorkbenchLegacyAccountScopeLoader(
        IApplicationDataSession db,
        IAgileGovernanceStore agile,
        CertificationWorkbenchExpectedAccessResolver expectedAccessResolver,
        CertificationWorkbenchOrganizationalPopulationResolver organizationalPopulationResolver
    )
    {
        _db = db;
        _agile = agile;
        _expectedAccessResolver = expectedAccessResolver;
        _organizationalPopulationResolver = organizationalPopulationResolver;
    }

    public async Task<List<Account>> LoadAsync(
        CertificationWorkbenchLegacyScopeSelection selection,
        CertificationWorkbenchResolvedLegacyScopeSelection resolvedSelection,
        CancellationToken cancellationToken
    )
    {
        var accountsQuery = _db.QueryAll<Account>()
            .Where(x => !x.IsDeleted);
        accountsQuery = ApplyTechnicalSelection(
            accountsQuery,
            resolvedSelection
        );

        var selectedPersonIds = resolvedSelection.Persons
            .Select(x => x.Id)
            .Distinct()
            .ToList();
        if (selectedPersonIds.Count > 0)
        {
            accountsQuery = accountsQuery.Where(x =>
                x.PersonId.HasValue
                && selectedPersonIds.Contains(x.PersonId.Value));
        }
        else if (selection.IsPersonScope)
        {
            accountsQuery = accountsQuery.Where(x => false);
        }

        accountsQuery = await ApplyOrganizationalSelectionAsync(
            accountsQuery,
            selection,
            resolvedSelection,
            cancellationToken
        );
        accountsQuery = await ApplyAgileSelectionAsync(
            accountsQuery,
            selection,
            cancellationToken
        );
        accountsQuery = await ApplyAccessSelectionAsync(
            accountsQuery,
            resolvedSelection,
            cancellationToken
        );

        return await accountsQuery
            .OrderBy(x => x.Username)
            .Take(300)
            .ToListAsync(cancellationToken);
    }

    private IQueryable<Account> ApplyTechnicalSelection(
        IQueryable<Account> accountsQuery,
        CertificationWorkbenchResolvedLegacyScopeSelection resolvedSelection
    )
    {
        if (resolvedSelection.Account is not null)
        {
            return accountsQuery.Where(x =>
                x.Id == resolvedSelection.Account.Id);
        }

        if (resolvedSelection.BusinessApplication is not null)
        {
            return accountsQuery.Where(x =>
                _db.QueryAll<ApplicationConnectorAccountRecipient>().Any(link =>
                    !link.IsDeleted
                    && link.AccountTechnicalConnection.AccountId == x.Id
                    && link.BusinessApplicationConnector.BusinessApplicationId
                        == resolvedSelection.BusinessApplication.Id));
        }

        return resolvedSelection.TechnicalPlatform is not null
            ? accountsQuery.Where(x =>
                x.TechnicalPlatformId == resolvedSelection.TechnicalPlatform.Id)
            : accountsQuery;
    }

    private async Task<IQueryable<Account>> ApplyOrganizationalSelectionAsync(
        IQueryable<Account> accountsQuery,
        CertificationWorkbenchLegacyScopeSelection selection,
        CertificationWorkbenchResolvedLegacyScopeSelection resolvedSelection,
        CancellationToken cancellationToken
    )
    {
        if (resolvedSelection.OrganizationUnit is not null)
        {
            var organizationPersonIds = await _organizationalPopulationResolver
                .ResolveOrganizationUnitPersonIdsAsync(
                    resolvedSelection.OrganizationUnit.Id,
                    selection.IncludeOrganizationDescendants,
                    cancellationToken
                );
            accountsQuery = accountsQuery.Where(x =>
                x.PersonId.HasValue
                && organizationPersonIds.Contains(x.PersonId.Value));
        }

        if (resolvedSelection.Position is not null)
        {
            var positionPersonIds = await _organizationalPopulationResolver
                .ResolvePositionPersonIdsAsync(
                    resolvedSelection.Position.Id,
                    cancellationToken
                );
            accountsQuery = accountsQuery.Where(x =>
                x.PersonId.HasValue
                && positionPersonIds.Contains(x.PersonId.Value));
        }

        if (resolvedSelection.LaborRole is not null)
        {
            var laborRolePersonIds = await _organizationalPopulationResolver
                .ResolveLaborRolePersonIdsAsync(
                    resolvedSelection.LaborRole.Id,
                    cancellationToken
                );
            accountsQuery = accountsQuery.Where(x =>
                x.PersonId.HasValue
                && laborRolePersonIds.Contains(x.PersonId.Value));
        }

        return accountsQuery;
    }

    private async Task<IQueryable<Account>> ApplyAgileSelectionAsync(
        IQueryable<Account> accountsQuery,
        CertificationWorkbenchLegacyScopeSelection selection,
        CancellationToken cancellationToken
    )
    {
        if (!IsAgileScope(selection.ScopeType))
        {
            return accountsQuery;
        }

        var agileRows = await _agile.QueryAsync(
            AgileReadModel.PersonIdsByScope,
            new Dictionary<string, object?>
            {
                ["@tribeCode"] = selection.TribeCode,
                ["@squadCode"] = selection.SquadCode,
                ["@chapterCode"] = selection.ChapterCode,
                ["@guildCode"] = selection.GuildCode
            },
            cancellationToken
        );
        var agilePersonIds = agileRows
            .Select(x =>
                x.TryGetValue("PersonId", out var value)
                && value is not null
                    ? Convert.ToInt64(value)
                    : 0L)
            .Where(x => x > 0)
            .Distinct()
            .ToList();
        return accountsQuery.Where(x => x.PersonId.HasValue && agilePersonIds.Contains(x.PersonId.Value));
    }

    private async Task<IQueryable<Account>> ApplyAccessSelectionAsync(
        IQueryable<Account> accountsQuery,
        CertificationWorkbenchResolvedLegacyScopeSelection resolvedSelection,
        CancellationToken cancellationToken
    )
    {
        if (resolvedSelection.TechnicalRole is not null)
        {
            var accountIdsForRole = await _db.QueryAll<AccountTechnicalRoleAssignment>()
                .Where(x =>
                    !x.IsDeleted
                    && x.TechnicalRoleId == resolvedSelection.TechnicalRole.Id)
                .Select(x => x.AccountId)
                .Distinct()
                .ToListAsync(cancellationToken);
            var expectedPersonIdsForRole = await _expectedAccessResolver
                .ResolvePersonIdsForTechnicalAccessAsync(
                    resolvedSelection.TechnicalRole.Id,
                    null,
                    cancellationToken
                );
            accountsQuery = accountsQuery.Where(x =>
                accountIdsForRole.Contains(x.Id)
                || (x.PersonId.HasValue
                    && expectedPersonIdsForRole.Contains(x.PersonId.Value)));
        }

        if (resolvedSelection.TechnicalPermission is not null)
        {
            var accountIdsForPermission = await _db.QueryAll<AccountTechnicalPermissionAssignment>()
                .Where(x =>
                    !x.IsDeleted
                    && x.TechnicalPermissionId == resolvedSelection.TechnicalPermission.Id)
                .Select(x => x.AccountId)
                .Distinct()
                .ToListAsync(cancellationToken);
            var expectedPersonIdsForPermission = await _expectedAccessResolver
                .ResolvePersonIdsForTechnicalAccessAsync(
                    null,
                    resolvedSelection.TechnicalPermission.Id,
                    cancellationToken
                );
            accountsQuery = accountsQuery.Where(x =>
                accountIdsForPermission.Contains(x.Id)
                || (x.PersonId.HasValue
                    && expectedPersonIdsForPermission.Contains(x.PersonId.Value)));
        }

        return accountsQuery;
    }

    private static bool IsAgileScope(
        string scopeType
    )
    {
        return scopeType.Equals(
                "Tribe",
                StringComparison.OrdinalIgnoreCase
            )
            || scopeType.Equals(
                "Squad",
                StringComparison.OrdinalIgnoreCase
            )
            || scopeType.Equals(
                "Chapter",
                StringComparison.OrdinalIgnoreCase
            )
            || scopeType.Equals(
                "Guild",
                StringComparison.OrdinalIgnoreCase
            );
    }
}
