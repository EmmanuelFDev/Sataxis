using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface ITechnicalPlatformModelService
{
    Task<UseCaseResponse> CreateAsync(SaveTechnicalPlatformRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> SaveAsync(Guid id, PutTechnicalPlatformRequest request, CancellationToken cancellationToken = default);
    Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
}
