using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueFailureCauseDto(
    string Message,
    int Count);

public sealed record ExecutionQueueFailureItemDto(
    Guid Id,
    string Label,
    string Type,
    string Status,
    string Relationship,
    string Message,
    string CorrelationId,
    int Attempts,
    int MaxAttempts,
    DateTimeOffset? FinishedAt,
    bool IsHistoricalAttempt,
    bool IsAdministrativelyClosed,
    string TaskReference,
    ExecutionQueueResourceReferenceDto? PersonReference,
    ExecutionQueueActionCapabilitiesDto? ActionCapabilities);

public sealed record ExecutionQueueFailurePage(
    Guid QueueItemId,
    int AffectedCount,
    int CurrentFailureCount,
    int HistoricalFailureCount,
    int ClosedFailureCount,
    int RetryableCount,
    IReadOnlyList<ExecutionQueueFailureCauseDto> Causes,
    PagedResult<ExecutionQueueFailureItemDto> Items);
