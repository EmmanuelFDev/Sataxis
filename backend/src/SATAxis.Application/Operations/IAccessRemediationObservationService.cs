using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Operations;

public interface IAccessRemediationObservationService
{
    Task<ExecutionQueueItemDto?> QueueManualFailureRecoveryAsync(Guid taskId, ManualFailureRecoveryRequest request,
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("La resolución de fallos manuales no está disponible.");
    Task<ExecutionQueueItemDto?> QueueExternalOutcomeRecoveryAsync(Guid executionId, ResolveExternalOutcomeRequest request,
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("La resolución de reservas externas no está disponible.");
    Task<ExecutionQueueItemDto?> QueueAsync(Guid taskId, string comment, CancellationToken cancellationToken = default);
    Task<ExecutionQueueItemDto?> QueueForExecutionAsync(Guid executionId, string comment, CancellationToken cancellationToken = default);
    Task<ExecutionQueueBulkActionResultDto> QueueForExecutionsAsync(
        IReadOnlyList<Guid>? executionIds,
        string comment,
        CancellationToken cancellationToken = default);
    Task<ExecutionQueueItemDto?> QueueSapRecoveryAsync(Guid taskId, SapRoleRecoveryRequest request, CancellationToken cancellationToken = default);
}
