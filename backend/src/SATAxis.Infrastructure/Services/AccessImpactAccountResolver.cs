using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class AccessImpactAccountResolver
{
    internal static async Task<Account?> ResolveForRoleAsync(
        SataxisDbContext db,
        Person? person,
        TechnicalRole role,
        Connector connector,
        CancellationToken cancellationToken
    )
    {
        if (person is null)
        {
            return null;
        }

        var query = ActiveAccountsForPerson(
            db,
            person.Id
        );
        var sameConnectorSystem = await query
            .OrderBy(account => account.Id)
            .FirstOrDefaultAsync(
                account =>
                    account.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId
                    && db.ApplicationConnectorAccountRecipients
                        .AsNoTracking()
                        .IgnoreQueryFilters()
                        .Any(link =>
                            !link.IsDeleted
                            && link.AccountTechnicalConnection.AccountId == account.Id
                            && link.AccountTechnicalConnection.ConnectorId == link.BusinessApplicationConnector.ConnectorId
                            && link.BusinessApplicationConnector.BusinessApplicationId == role.BusinessApplicationId
                            && link.BusinessApplicationConnector.ConnectorId == role.ConnectorId
                        ),
                cancellationToken
            );

        return sameConnectorSystem;
    }

    internal static async Task<Account?> ResolveForPermissionAsync(
        SataxisDbContext db,
        Person person,
        TechnicalPermission permission,
        Connector? connector,
        string[] activeStatuses,
        CancellationToken cancellationToken
    )
    {
        var query = ActiveAccountsForPerson(
            db,
            person.Id
        );
        var technicalPlatformId = connector?.TechnicalConnection.TechnicalPlatformId
            ?? await db.Connectors
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(item => !item.IsDeleted && item.Id == permission.ConnectorId)
                .Select(item => (long?)item.TechnicalConnection.TechnicalPlatformId)
                .FirstOrDefaultAsync(cancellationToken);

        if (!technicalPlatformId.HasValue)
        {
            return null;
        }

        var expectedReceiver = await (
            from link in db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            join accountTechnicalConnection in db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join candidate in query
                on accountTechnicalConnection.AccountId equals candidate.Id
            where !link.IsDeleted
                  && !accountTechnicalConnection.IsDeleted
                  && accountTechnicalConnection.ConnectorId == permission.ConnectorId
                  && link.BusinessApplicationConnector.BusinessApplicationId == permission.BusinessApplicationId
                  && link.BusinessApplicationConnector.ConnectorId == permission.ConnectorId
                  && candidate.TechnicalPlatformId == technicalPlatformId.Value
                  && activeStatuses.Contains(link.Status)
            orderby candidate.Id
            select candidate
        ).FirstOrDefaultAsync(cancellationToken);

        if (expectedReceiver is not null)
        {
            return expectedReceiver;
        }

        if (connector?.TechnicalConnection.TechnicalPlatformId is long connectorTechnicalPlatformId)
        {
            var byConnector = await query.FirstOrDefaultAsync(
                account =>
                    account.TechnicalPlatformId == connectorTechnicalPlatformId
                    && db.ApplicationConnectorAccountRecipients
                        .AsNoTracking()
                        .IgnoreQueryFilters()
                        .Any(link =>
                            !link.IsDeleted
                            && link.AccountTechnicalConnection.AccountId == account.Id
                            && link.AccountTechnicalConnection.ConnectorId == link.BusinessApplicationConnector.ConnectorId
                            && link.BusinessApplicationConnector.BusinessApplicationId == permission.BusinessApplicationId
                            && link.BusinessApplicationConnector.ConnectorId == permission.ConnectorId
                        ),
                cancellationToken
            );

            if (byConnector is not null)
            {
                return byConnector;
            }
        }

        return await query.FirstOrDefaultAsync(
            account =>
                account.TechnicalPlatformId == technicalPlatformId.Value
                && db.ApplicationConnectorAccountRecipients
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .Any(link =>
                        !link.IsDeleted
                        && link.AccountTechnicalConnection.AccountId == account.Id
                            && link.AccountTechnicalConnection.ConnectorId == link.BusinessApplicationConnector.ConnectorId
                        && link.BusinessApplicationConnector.BusinessApplicationId == permission.BusinessApplicationId
                        && link.BusinessApplicationConnector.ConnectorId == permission.ConnectorId
                    ),
            cancellationToken
        );
    }

    private static IQueryable<Account> ActiveAccountsForPerson(
        SataxisDbContext db,
        long personId
    )
    {
        return db.Accounts
            .IgnoreQueryFilters()
            .Where(account =>
                !account.IsDeleted
                && account.PersonId == personId
                && account.Status != "Disabled"
                && account.Status != "Revoked"
            );
    }
}
