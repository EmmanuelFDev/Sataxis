using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeCatalogService
{
    public async Task<OrganizationTreeCatalogCounts> CountsAsync(OrganizationCatalogTableRequest request,
        IReadOnlySet<string> grantedPermissions, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var assignments = await AssignmentsAsync(request, now, cancellationToken);
        var people = assignments.Select(assignment => assignment.PersonId).Distinct();
        var canReadPersons = grantedPermissions.Contains(PersonPermissions.Read);
        var persons = canReadPersons ? await people.CountAsync(cancellationToken) : 0;
        var accounts = grantedPermissions.Contains(AccountPermissions.Read)
            ? await db.Accounts.CountAsync(account => !account.IsDeleted && account.PersonId.HasValue
                && people.Contains(account.PersonId.Value), cancellationToken) : 0;
        var positions = grantedPermissions.Contains(PositionPermissions.Read)
            ? await PositionsQuery(assignments).CountAsync(cancellationToken) : 0;
        var laborRoles = grantedPermissions.Contains(LaborRolePermissions.Read)
            ? await LaborRolesQuery(assignments, now).CountAsync(cancellationToken) : 0;
        var canReadRoles = grantedPermissions.Contains(TechnicalRolePermissions.Read);
        var canReadPermissions = grantedPermissions.Contains(TechnicalPermissionPermissions.Read);
        var (roles, permissions) = canReadRoles || canReadPermissions
            ? await ExpectedTechnicalOriginsAsync(assignments, now, cancellationToken)
            : (Array.Empty<TechnicalOrigin>(), Array.Empty<TechnicalOrigin>());
        var agileCount = canReadPersons
            ? (await agile.SearchOrganizationAssignmentsAsync(request with { Page = 1, PageSize = 1, Search = null },
                cancellationToken)).Total : 0;
        return new(persons, accounts, positions, laborRoles, canReadRoles ? roles.Count : 0,
            canReadPermissions ? permissions.Count : 0, agileCount);
    }
}
