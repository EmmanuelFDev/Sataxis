namespace SATAxis.Application.Operations;

public interface ICostCenterApplicationService
{
    Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<UseCaseResponse> CreateAsync(
        SaveCostCenterRequest request,
        CancellationToken cancellationToken = default);

    Task<UseCaseResponse> UpdateAsync(
        Guid id,
        PutCostCenterRequest request,
        SATAxis.Application.Common.UpdateIntent updateIntent,
        CancellationToken cancellationToken = default);
}
