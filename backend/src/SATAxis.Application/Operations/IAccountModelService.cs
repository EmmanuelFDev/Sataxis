using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IAccountModelService
{
    Task<UseCaseResponse> SaveModelAsync(Guid personId, Guid accountId, SaveAccountModelRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> PreviewAccountModelApprovalsAsync(Guid personId, Guid accountId, SaveAccountModelRequest request,
        Guid requester, CancellationToken cancellationToken = default);
    Task ApplyModelByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default);
    Task ApplyCreationPlanByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default);
    Task<LogicalAccountAutomationResult> ResolveLogicalAccountRequirementByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default);
}
