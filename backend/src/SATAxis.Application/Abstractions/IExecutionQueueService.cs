using SATAxis.Application.Common;

namespace SATAxis.Application.Abstractions;

public interface IExecutionQueueService
{
    Task<ExecutionQueueItemDto?> CloseAdministrativeAsync(Guid id,
        SATAxis.Application.Operations.CloseAdministrativeRequest request, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("El cierre administrativo no está disponible.");
    Task<IReadOnlyDictionary<Guid, SATAxis.Application.Operations.ExecutionQueueActionCapabilitiesDto?>> GetActionCapabilitiesAsync(
        IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("No está disponible la consulta de capacidades de los trabajos.");
    Task<SATAxis.Application.Operations.ExecutionQueueRetryPlanDto?> GetDescendantRetryPlanAsync(Guid id,
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("No está disponible la preparación de reintentos derivados.");
    Task<SATAxis.Application.Operations.ExecutionQueueRetryResultDto?> RetryDescendantsAsync(Guid id,
        SATAxis.Application.Operations.RetryExecutionQueueDescendantsRequest request, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("No está disponible el reintento de operaciones derivadas.");
    Task<ExecutionQueueItemDto?> RecoverOperabilityAsync(Guid id,
        SATAxis.Application.Operations.RecoverOperabilityRequest request, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("La recuperación de operabilidad no está disponible.");
    Task<ExecutionQueueItemDto> EnqueueAsync(
        EnqueueExecutionRequest request,
        CancellationToken cancellationToken = default
    );
    Task<ExecutionQueueItemDto> EnqueueSmokeTestAsync(string queueName,
        CancellationToken cancellationToken = default) => EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueSystemJobTypes.QueueSmokeTest, QueueName: queueName, PayloadJson: "{}",
            Priority: "Critical", PriorityWeight: 1, RequestSource: "QueueDiagnostics",
            EntityType: "ExecutionQueue", MaxAttempts: 1), cancellationToken);

    Task<PagedResult<ExecutionQueueItemDto>> ListAsync(
        PagedRequest request,
        string? status = null,
        string? queueName = null,
        string? jobType = null,
        CancellationToken cancellationToken = default,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null
    );

    Task<ExecutionQueueItemDto?> GetByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default
    );

    Task<SATAxis.Application.Operations.PolicyAccessReconciliationCheckpoint> ConfirmContextualModelPopulationByInternalIdAsync(
        long internalId, string workerName, CancellationToken cancellationToken = default
    ) => throw new InvalidOperationException("No está disponible la confirmación del alcance contextual; no se permite programar hijos sin confirmarlo.");

    Task<ExecutionQueueItemDto?> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueBulkActionResultDto> ExecuteBulkActionAsync(
        ExecutionQueueBulkActionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<PagedResult<ExecutionQueueItemLogDto>> LogsByInternalIdAsync(
        PagedRequest request,
        long? internalExecutionQueueItemId = null,
        string? level = null,
        string? status = null,
        string? queueName = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    );

    Task<PagedResult<ExecutionQueueItemLogDto>> LogsByPublicIdAsync(
        PagedRequest request,
        Guid? executionQueueItemId = null,
        string? level = null,
        string? status = null,
        string? queueName = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueRealtimeBatchDto> RealtimeChangesAsync(
        long? internalAfterLogId,
        int batchSize = 300,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueMetricsDto> MetricsAsync(
        CancellationToken cancellationToken = default
    );

    Task<WorkerRuntimeSettingsDto> GetSettingsAsync(
        CancellationToken cancellationToken = default
    );

    Task<WorkerRuntimeSettingsDto> UpdateSettingsAsync(
        PutWorkerSettingsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<WorkerRuntimeSettingsDto> PauseGlobalAsync(
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<WorkerRuntimeSettingsDto> ResumeGlobalAsync(
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<WorkerRuntimeSettingsDto> ReloadConfigurationAsync(
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<PagedResult<WorkerControlCommandDto>> ControlCommandsAsync(
        PagedRequest request,
        string? status = null,
        string? commandType = null,
        CancellationToken cancellationToken = default
    );

    Task<WorkerControlCommandDto> RequestControlCommandAsync(
        RequestWorkerControlCommandRequest request,
        CancellationToken cancellationToken = default
    );

    Task<WorkerControlCommandDto?> ClaimControlCommandAsync(
        string workerName,
        CancellationToken cancellationToken = default
    );

    Task<WorkerControlCommandDto?> CompleteControlCommandByInternalIdAsync(
        long internalId,
        CompleteWorkerControlCommandRequest request,
        CancellationToken cancellationToken = default
    );

    Task<int> RecoverStaleRunningItemsAsync(
        CancellationToken cancellationToken = default
    );

    Task RegisterWorkerHeartbeatAsync(
        string workerName,
        int configuredThreads,
        int activeThreads,
        string status,
        long configVersion,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> ClaimNextAsync(
        string workerName,
        TimeSpan lockDuration,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> CompleteByInternalIdAsync(
        long internalId,
        CompleteExecutionQueueItemRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> CompleteOwnedByInternalIdAsync(
        long internalId,
        string workerName,
        CompleteExecutionQueueItemRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> RetryByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> RetryAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );
    Task<ExecutionQueueItemDto?> RetryAsync(Guid id, string? reason, CancellationToken cancellationToken = default)
        => RetryAsync(id, cancellationToken);

    Task<ExecutionQueueItemDto?> PauseByInternalIdAsync(
        long internalId,
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> PauseAsync(
        Guid id,
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> ResumeByInternalIdAsync(
        long internalId,
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> ResumeAsync(
        Guid id,
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> CancelByInternalIdAsync(
        long internalId,
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> CancelAsync(
        Guid id,
        string reason,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> UpdateProgressByInternalIdAsync(
        long internalId,
        UpdateExecutionQueueProgressRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> UpdateProgressAsync(
        Guid id,
        UpdateExecutionQueueProgressRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ExecutionQueueItemDto?> UpdateOwnedProgressByInternalIdAsync(
        long internalId,
        string workerName,
        TimeSpan lockDuration,
        UpdateExecutionQueueProgressRequest request,
        CancellationToken cancellationToken = default
    );

    Task HeartbeatByInternalIdAsync(
        long internalId,
        string workerName,
        TimeSpan lockDuration,
        CancellationToken cancellationToken = default
    );
}
