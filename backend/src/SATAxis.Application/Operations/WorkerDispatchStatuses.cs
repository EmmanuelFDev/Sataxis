using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public static class WorkerDispatchStatuses
{
    public const string PendingApproval = "PendingApproval";
    public const string WaitingManual = "WaitingManual";
    public const string Blocked = "Blocked";
    public const string DispatchFailed = "DispatchFailed";
    public const string Queued = "Queued";
}
