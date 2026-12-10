namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueBulkActionResultDto(
    int AffectedCount,
    IReadOnlyList<ExecutionQueueItemDto> Items
);
