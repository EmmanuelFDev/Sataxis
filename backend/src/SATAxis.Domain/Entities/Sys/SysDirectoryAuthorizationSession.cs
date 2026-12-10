namespace SATAxis.Domain.Entities;

public sealed class SysDirectoryAuthorizationSession
{
    public Guid Id { get; set; }
    public long SysUserId { get; set; }
    public string DirectoryRevision { get; set; } = string.Empty;
    public string DirectoryIdentity { get; set; } = string.Empty;
    public string VerifiedGroupsJson { get; set; } = "[]";
    public DateTimeOffset VerifiedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
