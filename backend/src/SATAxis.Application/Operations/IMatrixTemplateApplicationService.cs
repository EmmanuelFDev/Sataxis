using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IMatrixTemplateApplicationService
{
    Task<OperationResult<MatrixTemplateResponse>> SaveDefinitionAsync(Guid? id, SaveMatrixTemplateRequest input,
        PutMatrixTemplateRequest? request = null, CancellationToken cancellationToken = default);
    Task<MatrixTemplateResponse?> GetDefinitionAsync(Guid id, CancellationToken ct = default);
    Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);

    Task<OperationResult<IReadOnlyList<MatrixTemplateFieldResponse>>> GetFieldsAsync(
        Guid templateId,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<MatrixTemplateFieldResponse>> AddFieldAsync(
        Guid templateId,
        SaveMatrixTemplateFieldRequest field,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> DeleteTemplateAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> ApplyDeleteTemplateByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse?> ValidateTemplateMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task DecorateTemplateDeletionStateAsync(
        IReadOnlyCollection<MatrixTemplate> templates,
        CancellationToken cancellationToken = default
    );
}
