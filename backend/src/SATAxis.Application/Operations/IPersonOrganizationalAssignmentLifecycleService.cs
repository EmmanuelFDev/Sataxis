using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IPersonOrganizationalAssignmentLifecycleService
{
    Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El servicio no admite aplicar definiciones gobernadas de asignaciones.");

    Task<IReadOnlyList<PersonOrganizationalMovementItem>> GetMovementsAsync(Guid personId, CancellationToken ct = default);
    Task<UseCaseResponse> PreviewManualReturnApprovalAsync(Guid movementId, CancelOrganizationalPlanRequest request,
        Guid requesterId, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> CancelMovementAsync(Guid movementId, CancelOrganizationalPlanRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> CancelClosureAsync(Guid assignmentId, CancelOrganizationalPlanRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> ApplyPlanCancellationByInternalIdAsync(long assignmentId, long queueId, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> ApplyMovementByInternalIdAsync(long assignmentId, long queueId,
        CancellationToken cancellationToken = default);
    Task<UseCaseResponse> CreateAsync(
        CreatePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PreviewAssignmentApprovalAsync(CreatePersonOrganizationalAssignmentRequest request,
        Guid requester, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> PreviewPrimaryApprovalAsync(Guid id, MakePrimaryPersonOrganizationalAssignmentRequest request,
        Guid requester, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> PreviewRemovalApprovalAsync(Guid id, DateTimeOffset? effectiveAt, Guid requester,
        CancellationToken cancellationToken = default);

    Task<UseCaseResponse> MoveAsync(
        Guid id,
        MovePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PreviewMovementApprovalAsync(Guid id, MovePersonOrganizationalAssignmentRequest request,
        Guid requesterId, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> CloseAsync(
        Guid id,
        ClosePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyCloseByInternalIdAsync(
        long internalId,
        DateTimeOffset effectiveAt,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> MakePrimaryAsync(
        Guid id,
        MakePrimaryPersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> CancelFutureAsync(
        Guid id,
        OrganizationalAssignmentReasonRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApplyCancelFutureByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );
}
