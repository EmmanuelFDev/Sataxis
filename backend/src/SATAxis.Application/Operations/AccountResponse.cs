using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccountResponse(
    Guid Id,
    Guid? PersonId,
    Guid TechnicalPlatformId,
    string Username,
    string NormalizedUsername,
    string? Domain,
    string AccountType,
    string Status,
    DateTimeOffset? LastLoginAt,
    DateTimeOffset? CreatedOnPlatformAt,
    DateTimeOffset? ExpiresAt,
    bool IsPrivileged,
    bool IsTechnical,
    bool IsOrphan,
    string Source,
    string Notes,
    DateTimeOffset CreatedAt,
    Guid? CreatedBySysUserPublicId,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBySysUserPublicId,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBySysUserPublicId,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    bool OwnershipChangePending,
    Guid? OwnershipChangeTaskId,
    byte[] RowVersion
)
{
    public string? TechnicalPlatformName { get; init; }
    public string? TechnicalPlatformCode { get; init; }
    public string? PersonName { get; init; }
    public string? PersonEmployeeNumber { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
