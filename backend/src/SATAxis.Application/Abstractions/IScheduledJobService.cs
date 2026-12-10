using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IScheduledJobService
{
    Task<UseCaseResponse> CreateConfigurationAsync(ScheduledJob request, CancellationToken cancellationToken = default, string? operationReason = null);
    Task ApplyConfigurationByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
    Task<ScheduledJobResponse> ToResponseAsync(
        ScheduledJob job,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<ScheduledJobResponse>> ToResponsesAsync(
        IReadOnlyCollection<ScheduledJob> jobs,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdateConfigurationAsync(Guid id, PutScheduledJobRequest request, CancellationToken cancellationToken = default);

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
        IReadOnlyCollection<ScheduledJob> jobs,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> EnableAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> DisableAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<ScheduledJobRunDto?> RunAuthorizedByInternalTaskIdAsync(Guid id, long taskId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("La ejecución manual autorizada no está disponible.");

    Task<ScheduledJobRunDto?> RunNowAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledQueueOverviewDto> GetQueueOverviewAsync(
        bool paused,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledQueueOverviewDto> GetQueueOverviewAsync(
        bool paused,
        ScheduledQueueQueryRequest query,
        CancellationToken cancellationToken = default
    );

    Task<ScheduledJobRunHistoryDto?> GetRunsAsync(
        Guid id,
        int pageSize,
        CancellationToken cancellationToken = default,
        int page = 1,
        string? sortBy = null,
        string? sortDir = null
    );

}
