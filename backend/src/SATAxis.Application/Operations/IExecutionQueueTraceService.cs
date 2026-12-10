namespace SATAxis.Application.Operations;

public interface IExecutionQueueTraceService
{
    Task<ExecutionQueueTracePage?> GetAsync(Guid queueItemId, string section = "tasks",
        int page = 1, int pageSize = 20, CancellationToken cancellationToken = default,
        string? sortBy = null, string? sortDir = null, string? search = null, string? status = null,
        bool directChildrenOnly = false);

    Task<ExecutionQueueFailurePage?> GetFailuresAsync(Guid queueItemId,
        int page = 1, int pageSize = 20, bool includeHistorical = false, string? search = null,
        CancellationToken cancellationToken = default);
}
