using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface ICompanyModelService
{
    Task<Company?> GetForManagementAsync(Guid id, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> CreateAsync(CreateCompanyRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> SaveAsync(Guid id, PutCompanyRequest request, CancellationToken cancellationToken = default);
    Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
}
