namespace SATAxis.Application.DynamicQueries;

public sealed class AccountDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? PersonId { get; init; }
    public Guid TechnicalPlatformId { get; init; }
    public string Username { get; init; } = string.Empty;
    public string NormalizedUsername { get; init; } = string.Empty;
    public string? Domain { get; init; }
    public string AccountType { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset? LastLoginAt { get; init; }
    public DateTimeOffset? CreatedOnPlatformAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public bool IsPrivileged { get; init; }
    public string Source { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public PersonDynamicQueryDto? Person { get; init; }
    public TechnicalPlatformDynamicQueryDto? TechnicalPlatform { get; init; }
    public IReadOnlyCollection<AccountTechnicalConnectionDynamicQueryDto>? AccountTechnicalConnections { get; init; }
    public IReadOnlyCollection<AccountTechnicalPermissionAssignmentDynamicQueryDto>? TechnicalPermissionAssignments { get; init; }
    public IReadOnlyCollection<AccountTechnicalRoleAssignmentDynamicQueryDto>? TechnicalRoleAssignments { get; init; }
}
