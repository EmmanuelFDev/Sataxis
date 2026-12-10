using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IAccessRemediationTaskService
{
    Task<AccessRemediationTask?> SupplyOperationReasonAsync(Guid id, SupplyOperationReasonRequest request, CancellationToken cancellationToken = default);
    Task<AccessRemediationTask?> RecalculateAsync(Guid id, string comment, CancellationToken cancellationToken = default);
    Task<AccessDeviationRemediationContext?> GetDeviationContextAsync(Guid deviationId, CancellationToken ct = default);

    Task<AccessRemediationTask> PreviewCreationAsync(CreateAccessRemediationRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("La validación de remediación no está disponible.");

    Task<AccessRemediationTask> CreateAsync(
        CreateAccessRemediationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> AssignAsync(
        Guid id,
        Guid responsibleSysUserId,
        CancellationToken cancellationToken = default
    );
    Task<AccessRemediationTask?> AssignAsync(Guid id, Guid responsibleSysUserId, string? operationReason,
        CancellationToken cancellationToken) => AssignAsync(id, responsibleSysUserId, cancellationToken);

    Task<AccessRemediationTask?> ApproveAsync(
        Guid id,
        string comment,
        CancellationToken cancellationToken = default,
        Guid? workflowId = null,
        int? expectedLevel = null,
        Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null
    );

    Task<AccessRemediationTask?> RejectAsync(
        Guid id,
        string comment,
        CancellationToken cancellationToken = default,
        Guid? workflowId = null,
        int? expectedLevel = null,
        Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null
    );

    Task<AccessRemediationTask?> CompleteManualAsync(
        Guid id,
        AccessRemediationManualCompletionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> VerifyAsync(
        Guid id,
        AccessRemediationVerificationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> ReopenAsync(
        Guid id,
        string comment,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> RegisterExceptionAsync(
        Guid id,
        AccessRemediationExceptionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> QueueAsync(
        Guid id,
        QueueAccessRemediationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationBulkQueueResultDto> ApplyAsync(
        ApplyAccessRemediationTasksRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> AssignByInternalIdAsync(
        long internalId,
        long internalResponsibleSysUserId,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> ApproveByInternalIdAsync(
        long internalId,
        string comment,
        CancellationToken cancellationToken = default,
        Guid? workflowId = null,
        int? expectedLevel = null,
        Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null
    );

    Task<AccessRemediationTask?> RejectByInternalIdAsync(
        long internalId,
        string comment,
        CancellationToken cancellationToken = default,
        Guid? workflowId = null,
        int? expectedLevel = null,
        Guid? obligationId = null, Guid? cycleId = null, string? rowVersion = null
    );

    Task<AccessRemediationTask?> CompleteManualByInternalIdAsync(
        long internalId,
        AccessRemediationManualCompletionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> VerifyByInternalIdAsync(
        long internalId,
        AccessRemediationVerificationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> ReopenByInternalIdAsync(
        long internalId,
        string comment,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationTask?> RegisterExceptionByInternalIdAsync(
        long internalId,
        AccessRemediationExceptionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccessRemediationOperationalRow>> ListOperationalAsync(
        AccessRemediationOperationalFilter filter,
        CancellationToken cancellationToken = default
    );

    Task<AccessRemediationOperationalPage> ListOperationalPageAsync(
        AccessRemediationOperationalFilter filter, int page, int pageSize,
        CancellationToken cancellationToken = default);

    Task<AccessRemediationOperationalRow?> GetOperationalAsync(Guid id, CancellationToken cancellationToken = default);

    Task<AutomatedRemediationResultDto?> ExecuteAutomatedByInternalIdAsync(
        long internalId,
        AutomatedRemediationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<PagedResult<AccessRemediationEventDto>> ListEventsAsync(
        Guid id,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    );
}
