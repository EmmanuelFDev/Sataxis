using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IOrganizationDirectoryQueryService
{
    Task<IReadOnlyList<OrganizationUnitDirectoryItem>> GetUnitsAsync(
        int limit = 500,
        CancellationToken cancellationToken = default
    );

    Task<PagedResult<OrganizationUnitDirectoryItem>> SearchUnitsAsync(
        PagedRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<OrganizationScopeSummary>> GetRootCompaniesAsync(
        CancellationToken cancellationToken = default
    );
    Task<OrganizationScopeSummary?> ResolveScopeAsync(
        string type,
        Guid id,
        CancellationToken cancellationToken = default
    );
}
