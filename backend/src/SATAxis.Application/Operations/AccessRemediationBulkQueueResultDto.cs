using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Operations;

public sealed record AccessRemediationBulkQueueResultDto(
    int QueuedCount,
    IReadOnlyList<ExecutionQueueItemDto> Items
);
