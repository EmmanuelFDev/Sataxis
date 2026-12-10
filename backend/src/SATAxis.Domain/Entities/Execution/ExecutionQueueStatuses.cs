namespace SATAxis.Domain.Entities;

public static class ExecutionQueueStatuses
{
    public const string Queued = "Queued";
    public const string Scheduled = "Scheduled";
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Retry = "Retry";
    public const string Paused = "Paused";
    public const string Cancelled = "Cancelled";
    public const string Rejected = "Rejected";
}
