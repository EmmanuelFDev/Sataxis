using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchScopeEntityLoader
{
    private readonly IApplicationDataSession _db;

    internal CertificationWorkbenchScopeEntityLoader(
        IApplicationDataSession db
    )
    {
        _db = db;
    }

    internal Task<CertificationWorkbenchScopeEntities> LoadMultidimensionalAsync(
        CertificationResolvedScope resolved,
        CancellationToken cancellationToken
    )
    {
        return LoadAsync(
            resolved.PersonIds.ToArray(),
            resolved.AccountIds.ToArray(),
            resolved.ConnectorIds.ToArray(),
            resolved.BusinessApplicationIds.ToArray(),
            resolved.RoleIds.ToArray(),
            resolved.PermissionIds.ToArray(),
            shouldRequireActiveConnectors: true,
            cancellationToken);
    }

    internal Task<CertificationWorkbenchScopeEntities> LoadDefinitionAsync(
        CertificationResolvedDefinitionScope resolved,
        CancellationToken cancellationToken
    )
    {
        return LoadAsync(
            resolved.PersonIds.ToArray(),
            resolved.AccountIds.ToArray(),
            resolved.ConnectorIds.ToArray(),
            resolved.BusinessApplicationIds.ToArray(),
            resolved.RoleIds.ToArray(),
            resolved.PermissionIds.ToArray(),
            shouldRequireActiveConnectors: false,
            cancellationToken);
    }

    internal async Task<IReadOnlyDictionary<Guid, string>> LoadPrimaryPositionNamesAsync(
        IReadOnlyCollection<long> personIds,
        DateTimeOffset instant,
        CancellationToken cancellationToken
    )
    {
        if (personIds.Count == 0) return new Dictionary<Guid, string>();

        var ids = personIds.Distinct().ToArray();
        var assignments = _db.QueryAll<PersonOrganizationalAssignment>()
            .OperationallyEffectiveAt(_db, instant)
            .Where(assignment => assignment.IsPrimary && ids.Contains(assignment.PersonId));
        var rows = await (
            from assignment in assignments
            join person in _db.QueryAll<Person>() on assignment.PersonId equals person.Id
            join pair in _db.QueryAll<OrganizationUnitPosition>() on assignment.OrganizationUnitPositionId equals pair.Id
            join position in _db.QueryAll<Position>() on pair.PositionId equals position.Id
            orderby assignment.ValidFrom descending, assignment.Id descending
            select new { PersonId = person.PublicId, PositionName = position.Name }
        ).ToListAsync(cancellationToken);

        return rows.GroupBy(row => row.PersonId)
            .ToDictionary(group => group.Key, group => group.First().PositionName);
    }

    internal async Task<CertificationWorkbenchTechnicalScopeEntities> LoadLegacyTechnicalScopeAsync(
        CertificationWorkbenchLegacyTechnicalScopeQuery query,
        CancellationToken cancellationToken
    )
    {
        var shouldLimitToResolvedEntities = query.IsIdentityDerivedScope
            || query.IsPersonScope;
        var rolesQuery = _db.QueryAll<TechnicalRole>()
            .Where(x => !x.IsDeleted);
        var permissionsQuery = _db.QueryAll<TechnicalPermission>()
            .Where(x => !x.IsDeleted);

        if (shouldLimitToResolvedEntities)
        {
            rolesQuery = rolesQuery.Where(x => query.RoleIds.Contains(x.Id));
            permissionsQuery = permissionsQuery.Where(x => query.PermissionIds.Contains(x.Id));
        }
        else
        {
            rolesQuery = rolesQuery.Where(x =>
                (query.BusinessApplication != null
                    && x.BusinessApplicationId == query.BusinessApplication.Id)
                || (query.TechnicalPlatform != null
                    && _db.QueryAll<Connector>().Any(connector =>
                        !connector.IsDeleted
                        && connector.Id == x.ConnectorId
                        && _db.QueryAll<TechnicalConnection>().Any(connection =>
                            connection.Id == connector.TechnicalConnectionId
                            && connection.TechnicalPlatformId == query.TechnicalPlatform.Id)))
                || (query.BusinessApplication == null
                    && query.TechnicalPlatform == null));
            permissionsQuery = permissionsQuery.Where(x =>
                (query.BusinessApplication != null
                    && x.BusinessApplicationId == query.BusinessApplication.Id)
                || (query.TechnicalPlatform != null
                    && _db.QueryAll<Connector>().Any(connector =>
                        !connector.IsDeleted
                        && connector.Id == x.ConnectorId
                        && _db.QueryAll<TechnicalConnection>().Any(connection =>
                            connection.Id == connector.TechnicalConnectionId
                            && connection.TechnicalPlatformId == query.TechnicalPlatform.Id)))
                || (query.BusinessApplication == null
                    && query.TechnicalPlatform == null));
        }

        if (query.SelectedRole is not null)
        {
            rolesQuery = rolesQuery.Where(x => x.Id == query.SelectedRole.Id);
            var selectedRolePermissionIds = await _db.QueryAll<TechnicalRolePermission>()
                .Where(x => x.TechnicalRoleId == query.SelectedRole.Id)
                .Select(x => x.TechnicalPermissionId)
                .Distinct()
                .ToListAsync(cancellationToken);
            permissionsQuery = permissionsQuery.Where(x =>
                selectedRolePermissionIds.Contains(x.Id));
        }

        if (query.SelectedPermission is not null)
        {
            permissionsQuery = permissionsQuery.Where(x =>
                x.Id == query.SelectedPermission.Id);
        }

        var roles = await rolesQuery
            .OrderBy(x => x.Name)
            .Take(120)
            .ToListAsync(cancellationToken);
        var permissions = await permissionsQuery
            .OrderBy(x => x.Name)
            .Take(120)
            .ToListAsync(cancellationToken);
        var connectors = await LoadLegacyConnectorsAsync(
            query,
            shouldLimitToResolvedEntities,
            cancellationToken
        );
        var applications = await LoadLegacyApplicationsAsync(
            query,
            shouldLimitToResolvedEntities,
            cancellationToken
        );

        return new CertificationWorkbenchTechnicalScopeEntities(
            connectors,
            applications,
            roles,
            permissions
        );
    }

    private async Task<CertificationWorkbenchScopeEntities> LoadAsync(
        long[] personIds,
        long[] accountIds,
        long[] connectorIds,
        long[] businessApplicationIds,
        long[] roleIds,
        long[] permissionIds,
        bool shouldRequireActiveConnectors,
        CancellationToken cancellationToken
    )
    {
        var persons = personIds.Length == 0
            ? new List<Person>()
            : await _db.QueryAll<Person>()
                .Where(person =>
                    !person.IsDeleted
                    && personIds.Contains(person.Id))
                .OrderBy(person => person.LastName)
                .ThenBy(person => person.FirstName)
                .ToListAsync(cancellationToken);
        var accounts = accountIds.Length == 0
            ? new List<Account>()
            : await _db.QueryAll<Account>()
                .Where(account =>
                    !account.IsDeleted
                    && accountIds.Contains(account.Id))
                .OrderBy(account => account.Username)
                .ToListAsync(cancellationToken);
        var applications = businessApplicationIds.Length == 0
            ? new List<BusinessApplication>()
            : await _db.QueryAll<BusinessApplication>()
                .Where(application =>
                    !application.IsDeleted
                    && businessApplicationIds.Contains(application.Id))
                .OrderBy(application => application.Name)
                .ToListAsync(cancellationToken);
        var roles = roleIds.Length == 0
            ? new List<TechnicalRole>()
            : await _db.QueryAll<TechnicalRole>()
                .Where(role =>
                    !role.IsDeleted
                    && roleIds.Contains(role.Id))
                .OrderBy(role => role.Name)
                .ToListAsync(cancellationToken);
        var permissions = permissionIds.Length == 0
            ? new List<TechnicalPermission>()
            : await _db.QueryAll<TechnicalPermission>()
                .Where(permission =>
                    !permission.IsDeleted
                    && permissionIds.Contains(permission.Id))
                .OrderBy(permission => permission.Name)
                .ToListAsync(cancellationToken);

        var connectorsQuery = _db.QueryAll<Connector>()
            .Where(connector =>
                !connector.IsDeleted
                && connectorIds.Contains(connector.Id));
        if (shouldRequireActiveConnectors)
        {
            connectorsQuery = connectorsQuery.Where(connector =>
                connector.Status == "Active");
        }
        var connectors = connectorIds.Length == 0
            ? new List<Connector>()
            : await connectorsQuery
                .OrderBy(connector => connector.Name)
                .ToListAsync(cancellationToken);

        return new CertificationWorkbenchScopeEntities(
            persons,
            accounts,
            connectors,
            applications,
            roles,
            permissions);
    }

    private async Task<List<Connector>> LoadLegacyConnectorsAsync(
        CertificationWorkbenchLegacyTechnicalScopeQuery query,
        bool shouldLimitToResolvedEntities,
        CancellationToken cancellationToken
    )
    {
        var connectorsQuery = _db.QueryAll<Connector>()
            .Where(x =>
                !x.IsDeleted
                && x.Status == "Active");
        if (query.ConnectorPublicIds.Count > 0)
        {
            connectorsQuery = connectorsQuery.Where(x =>
                query.ConnectorPublicIds.Contains(x.PublicId));
            if (shouldLimitToResolvedEntities
                && query.AccountTechnicalPlatformIds.Count > 0)
            {
                connectorsQuery = connectorsQuery.Where(x =>
                    query.AccountTechnicalPlatformIds.Contains(
                        x.TechnicalConnection.TechnicalPlatformId));
            }
        }
        else if (query.TechnicalPlatform is not null)
        {
            connectorsQuery = connectorsQuery.Where(x =>
                x.TechnicalConnection.TechnicalPlatformId == query.TechnicalPlatform.Id);
        }
        else if (shouldLimitToResolvedEntities
            && query.AccountTechnicalPlatformIds.Count > 0)
        {
            connectorsQuery = connectorsQuery.Where(x =>
                query.AccountTechnicalPlatformIds.Contains(
                    x.TechnicalConnection.TechnicalPlatformId));
        }

        return await connectorsQuery
            .OrderBy(x => x.Name)
            .Take(20)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<BusinessApplication>> LoadLegacyApplicationsAsync(
        CertificationWorkbenchLegacyTechnicalScopeQuery query,
        bool shouldLimitToResolvedEntities,
        CancellationToken cancellationToken
    )
    {
        if (query.BusinessApplication is not null)
        {
            return new List<BusinessApplication>
            {
                query.BusinessApplication
            };
        }

        if (shouldLimitToResolvedEntities)
        {
            return await _db.QueryAll<BusinessApplication>()
                .Where(x =>
                    !x.IsDeleted
                    && query.BusinessApplicationIds.Contains(x.Id))
                .OrderBy(x => x.Name)
                .Take(50)
                .ToListAsync(cancellationToken);
        }

        return await _db.QueryAll<BusinessApplication>()
            .Where(x =>
                !x.IsDeleted
                && (query.TechnicalPlatform == null
                    || ApplicationPlatformScopeQuery.From(_db.QueryAll<BusinessApplicationConnector>()).Any(applicationPlatform =>
                        applicationPlatform.BusinessApplicationId == x.Id
                        && applicationPlatform.TechnicalPlatformId == query.TechnicalPlatform.Id)))
            .OrderBy(x => x.Name)
            .Take(50)
            .ToListAsync(cancellationToken);
    }
}
