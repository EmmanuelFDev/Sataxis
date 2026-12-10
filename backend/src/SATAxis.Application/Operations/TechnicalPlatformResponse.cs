using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record TechnicalPlatformResponse(
    Guid Id,
    string Code,
    string Name,
    string Type,
    string Description,
    string Criticality,
    Guid? TechnicalOwnerPersonId,
    Guid? FunctionalOwnerPersonId,
    Guid? SecurityOwnerPersonId,
    string Environment,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBySysUserPublicId,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBySysUserPublicId,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBySysUserPublicId,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    byte[] RowVersion
)
{
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public string? FunctionalOwnerName { get; init; }
    public string? FunctionalOwnerEmployeeNumber { get; init; }
    public string? TechnicalOwnerName { get; init; }
    public string? TechnicalOwnerEmployeeNumber { get; init; }
    public string? SecurityOwnerName { get; init; }
    public string? SecurityOwnerEmployeeNumber { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
