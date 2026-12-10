using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IBusinessProcessModelService
{
    Task<UseCaseResponse> CreateAsync(SaveBusinessProcessRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> SaveAsync(Guid id, PutBusinessProcessRequest request, CancellationToken cancellationToken = default);
    Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
}
