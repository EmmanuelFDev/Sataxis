using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    public Task<PagedResult<PersonAgileRoleAssignmentItem>> SearchOrganizationAssignmentsAsync(
        OrganizationCatalogTableRequest request, CancellationToken cancellationToken = default)
        => SearchPersonAgileRoleAssignmentsCoreAsync(null, null, null, request.Search,
            request.Page, request.PageSize, null, cancellationToken, request.SortBy, request.SortDir,
            organizationScope: request);
}
