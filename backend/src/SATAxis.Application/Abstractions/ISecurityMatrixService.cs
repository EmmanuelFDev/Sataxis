using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface ISecurityMatrixService
{
    Task<OperationResult<SecurityMatrixResponse>> CreateDefinitionAsync(SaveSecurityMatrixRequest request,
        CancellationToken cancellationToken = default);
    Task<OperationResult<SecurityMatrixResponse>> UpdateDefinitionAsync(Guid id, PutSecurityMatrixRequest request,
        CancellationToken cancellationToken = default);
    Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> DeleteMatrixAsync(
        Guid matrixId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteMatrixByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyPublishVersionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateMatrixMutationAsync(
        Guid matrixId,
        CancellationToken cancellationToken = default
    );

    Task DecorateMatrixDeletionStateAsync(
        IReadOnlyCollection<SecurityMatrix> matrices,
        CancellationToken cancellationToken = default
    );

    Task<SecurityMatrixVersionResponse> CreateVersionAsync(
        Guid matrixId,
        string changeSummary,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> SubmitForApprovalAsync(
        Guid matrixId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApproveAsync(
        Guid matrixId,
        string comment,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> RejectAsync(
        Guid matrixId,
        string comment,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PublishAsync(
        Guid matrixId,
        CancellationToken cancellationToken = default
    );

    Task<object?> CompareVersionsAsync(
        Guid matrixId,
        Guid? fromVersionId,
        Guid? toVersionId,
        CancellationToken cancellationToken = default
    );

}
