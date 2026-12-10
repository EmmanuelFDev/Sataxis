using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IOrganizationUnitTypeModelService
{
    Task<UseCaseResponse> CreateAsync(SaveOrganizationUnitTypeRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> SaveAsync(Guid id, PutOrganizationUnitTypeRequest request, CancellationToken cancellationToken = default);
    Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
}
