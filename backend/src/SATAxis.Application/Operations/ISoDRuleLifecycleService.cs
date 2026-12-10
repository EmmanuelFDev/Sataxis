using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface ISoDRuleLifecycleService
{
    Task<OperationResult<SoDRuleResponse>> SaveDefinitionAsync(Guid? id, SaveSoDRuleRequest input,
        PutSoDRuleRequest? request = null, CancellationToken cancellationToken = default);
    Task<SoDRuleResponse?> GetDefinitionAsync(Guid id, CancellationToken ct = default);
    Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GovernedEntityStateDto>> GetGovernedStatesAsync(
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

}
