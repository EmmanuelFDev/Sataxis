namespace SATAxis.Domain.Entities;

public static class AccountTechnicalConnectionResolutionStatuses
{
    public const string PendingResolution = "PendingResolution";
    public const string NameMatched = "NameMatched";
    public const string Verified = "Verified";
    public const string NaturalKeyVerified = "NaturalKeyVerified";
    public const string Conflict = "Conflict";
    public const string NotFound = "NotFound";
    public const string Recreated = "Recreated";
    public const string TechnicalError = "TechnicalError";
}
