namespace SATAxis.Application.Batch;

public sealed record ScheduledJobExecutionRequest(
    long ScheduledJobId,
    string ReportCode,
    string Format,
    string FiltersJson,
    bool Notify,
    string NotifyChannel,
    string NotifyTo,
    long ParentExecutionQueueItemId,
    string RawPayload,
    Guid? ExecutionQueueItemPublicId = null
);
