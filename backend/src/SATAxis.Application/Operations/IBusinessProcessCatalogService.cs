using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IBusinessProcessCatalogService
{
    Task<PagedResult<BusinessProcess>> ListAsync(
        PagedRequest request,
        CancellationToken cancellationToken = default
    );
}
