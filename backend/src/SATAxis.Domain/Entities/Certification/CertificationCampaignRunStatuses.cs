namespace SATAxis.Domain.Entities;

public static class CertificationCampaignRunStatuses
{
    public const string Queued = "Queued";
    public const string Running = "Running";
    public const string Paused = "Paused";
    public const string PendingVerification = "PendingVerification";
    public const string Verified = "Verified";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";
}
