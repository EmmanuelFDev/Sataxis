using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchLegacyScopeSelectionResolver
{
    private readonly IApplicationDataSession _db;

    public CertificationWorkbenchLegacyScopeSelectionResolver(
        IApplicationDataSession db
    )
    {
        _db = db;
    }

    public async Task<CertificationWorkbenchResolvedLegacyScopeSelection> ResolveAsync(
        CertificationWorkbenchLegacyScopeSelection selection,
        CancellationToken cancellationToken
    )
    {
        var technicalPlatformsQuery = _db.QueryAll<TechnicalPlatform>()
            .Where(x => !x.IsDeleted);
        var technicalPlatform = selection.TechnicalPlatformPublicId.HasValue
            ? await technicalPlatformsQuery.FirstOrDefaultAsync(
                x => x.PublicId == selection.TechnicalPlatformPublicId.Value,
                cancellationToken
            )
            : null;
        var application = selection.BusinessApplicationPublicId.HasValue
            ? await _db.QueryAll<BusinessApplication>().FirstOrDefaultAsync(
                x => !x.IsDeleted
                    && x.PublicId == selection.BusinessApplicationPublicId.Value,
                cancellationToken
            )
            : null;

        if (application is not null
            && technicalPlatform is null)
        {
            technicalPlatform = await ResolveSingleApplicationPlatformAsync(
                application.Id,
                technicalPlatformsQuery,
                cancellationToken
            );
        }

        var organizationUnit = selection.OrganizationUnitPublicId.HasValue
            ? await _db.QueryAll<OrganizationUnit>().FirstOrDefaultAsync(
                x => !x.IsDeleted
                    && x.PublicId == selection.OrganizationUnitPublicId.Value,
                cancellationToken
            )
            : null;
        var position = selection.PositionPublicId.HasValue
            ? await _db.QueryAll<Position>().FirstOrDefaultAsync(
                x => !x.IsDeleted
                    && x.PublicId == selection.PositionPublicId.Value,
                cancellationToken
            )
            : null;
        var laborRole = selection.LaborRolePublicId.HasValue
            ? await _db.QueryAll<LaborRole>()
                .OperationallyEffective()
                .FirstOrDefaultAsync(
                    x => x.PublicId == selection.LaborRolePublicId.Value,
                    cancellationToken
                )
            : null;
        var account = selection.AccountPublicId.HasValue
            ? await _db.QueryAll<Account>().FirstOrDefaultAsync(
                x => !x.IsDeleted
                    && x.PublicId == selection.AccountPublicId.Value,
                cancellationToken
            )
            : null;
        var technicalRole = selection.TechnicalRolePublicId.HasValue
            ? await _db.QueryAll<TechnicalRole>().FirstOrDefaultAsync(
                x => !x.IsDeleted
                    && x.PublicId == selection.TechnicalRolePublicId.Value,
                cancellationToken
            )
            : null;
        var technicalPermission = selection.TechnicalPermissionPublicId.HasValue
            ? await _db.QueryAll<TechnicalPermission>().FirstOrDefaultAsync(
                x => !x.IsDeleted
                    && x.PublicId == selection.TechnicalPermissionPublicId.Value,
                cancellationToken
            )
            : null;

        application ??= await ResolveSelectedAccessApplicationAsync(
            technicalRole,
            technicalPermission,
            cancellationToken
        );
        technicalPlatform ??= await ResolveSelectedAccessPlatformAsync(
            technicalRole,
            technicalPermission,
            technicalPlatformsQuery,
            cancellationToken
        );

        var persons = selection.PersonPublicIds.Count > 0
            ? await _db.QueryAll<Person>()
                .Where(x =>
                    !x.IsDeleted
                    && selection.PersonPublicIds.Contains(x.PublicId))
                .OrderBy(x => x.LastName)
                .ThenBy(x => x.FirstName)
                .ToListAsync(cancellationToken)
            : new List<Person>();

        return new CertificationWorkbenchResolvedLegacyScopeSelection(
            technicalPlatform,
            application,
            organizationUnit,
            position,
            laborRole,
            account,
            technicalRole,
            technicalPermission,
            persons
        );
    }

    private async Task<TechnicalPlatform?> ResolveSingleApplicationPlatformAsync(
        long businessApplicationId,
        IQueryable<TechnicalPlatform> technicalPlatformsQuery,
        CancellationToken cancellationToken
    )
    {
        var platformIds = await ApplicationPlatformScopeQuery.From(_db.QueryAll<BusinessApplicationConnector>())
            .Where(x =>
                x.BusinessApplicationId == businessApplicationId)
            .Select(x => x.TechnicalPlatformId)
            .Distinct()
            .Take(2)
            .ToListAsync(cancellationToken);
        if (platformIds.Count != 1)
        {
            return null;
        }

        return await technicalPlatformsQuery.FirstOrDefaultAsync(
            x => x.Id == platformIds[0],
            cancellationToken
        );
    }

    private async Task<BusinessApplication?> ResolveSelectedAccessApplicationAsync(
        TechnicalRole? technicalRole,
        TechnicalPermission? technicalPermission,
        CancellationToken cancellationToken
    )
    {
        if (technicalRole?.BusinessApplicationId is long roleApplicationId)
        {
            var application = await FindApplicationAsync(
                roleApplicationId,
                cancellationToken
            );
            if (application is not null)
            {
                return application;
            }
        }

        return technicalPermission?.BusinessApplicationId is long permissionApplicationId
            ? await FindApplicationAsync(
                permissionApplicationId,
                cancellationToken
            )
            : null;
    }

    private Task<BusinessApplication?> FindApplicationAsync(
        long applicationId,
        CancellationToken cancellationToken
    )
    {
        return _db.QueryAll<BusinessApplication>().FirstOrDefaultAsync(
            x => !x.IsDeleted
                && x.Id == applicationId,
            cancellationToken
        );
    }

    private async Task<TechnicalPlatform?> ResolveSelectedAccessPlatformAsync(
        TechnicalRole? technicalRole,
        TechnicalPermission? technicalPermission,
        IQueryable<TechnicalPlatform> technicalPlatformsQuery,
        CancellationToken cancellationToken
    )
    {
        if (technicalRole?.ConnectorId is long roleConnectorId)
        {
            var rolePlatform = await ResolveConnectorPlatformAsync(
                roleConnectorId,
                technicalPlatformsQuery,
                cancellationToken
            );
            if (rolePlatform is not null)
            {
                return rolePlatform;
            }
        }

        return technicalPermission is not null
            ? await ResolveConnectorPlatformAsync(
                technicalPermission.ConnectorId,
                technicalPlatformsQuery,
                cancellationToken
            )
            : null;
    }

    private async Task<TechnicalPlatform?> ResolveConnectorPlatformAsync(
        long connectorId,
        IQueryable<TechnicalPlatform> technicalPlatformsQuery,
        CancellationToken cancellationToken
    )
    {
        var platformId = await _db.QueryAll<Connector>()
            .Where(x =>
                !x.IsDeleted
                && x.Id == connectorId)
            .Select(x => (long?)x.TechnicalConnection.TechnicalPlatformId)
            .FirstOrDefaultAsync(cancellationToken);
        return platformId.HasValue
            ? await technicalPlatformsQuery.FirstOrDefaultAsync(
                x => x.Id == platformId.Value,
                cancellationToken
            )
            : null;
    }
}
