using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IOrganizationTreeCatalogService
{
    Task<OrganizationTreeCatalogCounts> CountsAsync(OrganizationCatalogTableRequest request,
        IReadOnlySet<string> grantedPermissions, CancellationToken cancellationToken);

    Task<PagedResult<OrganizationPositionTableItem>> PositionsAsync(OrganizationCatalogTableRequest request, CancellationToken cancellationToken);
    Task<PagedResult<OrganizationLaborRoleTableItem>> LaborRolesAsync(OrganizationCatalogTableRequest request, CancellationToken cancellationToken);
    Task<PagedResult<OrganizationTechnicalAccessTableItem>> TechnicalAccessAsync(bool roles, OrganizationCatalogTableRequest request, CancellationToken cancellationToken);
}
