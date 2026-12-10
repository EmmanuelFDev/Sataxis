using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IMatrixGroupManagementService
{
    Task<OperationResult<MatrixGroupResponse>> CreateAsync(
        MatrixGroup input,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<OperationResult<MatrixGroupResponse>> UpdateAsync(
        Guid id,
        PutMatrixGroupRequest input,
        CancellationToken cancellationToken = default
    );

    Task<MatrixGroupResponse?> GetDefinitionAsync(Guid id, CancellationToken ct = default);
    Task<PagedResult<MatrixGroupResponse>> SearchDefinitionsAsync(PagedRequest request, CancellationToken ct = default);
    Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);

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

    Task DecorateDeletionStateAsync(
        IReadOnlyCollection<MatrixGroup> groups,
        CancellationToken cancellationToken = default
    );
}
