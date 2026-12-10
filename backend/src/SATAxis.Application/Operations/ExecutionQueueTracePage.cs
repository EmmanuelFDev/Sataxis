using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueTracePage(
    Guid QueueItemId,
    Guid? ParentQueueItemId,
    string QueueStatus,
    string Section,
    ExecutionQueueTraceSummary Summary,
    PagedResult<ExecutionQueueTraceItem> Relations
)
{
    public IReadOnlyList<string> AvailableStatuses { get; init; } = [];
}
