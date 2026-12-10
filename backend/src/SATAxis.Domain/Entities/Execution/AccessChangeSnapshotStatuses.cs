namespace SATAxis.Domain.Entities;

public static class AccessChangeSnapshotStatuses
{
    public const string PendingApproval = "PendingApproval";
    public const string PendingExecution = "PendingExecution";
    public const string Scheduled = "Scheduled";
    public const string Running = "Running";
    public const string Paused = "Paused";
    public const string Retry = "Retry";
    public const string Applied = "Applied";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";
    public const string Rejected = "Rejected";
    public const string Reverted = "Reverted";
    public const string BlockedByStateConflict = "BlockedByStateConflict";
}
