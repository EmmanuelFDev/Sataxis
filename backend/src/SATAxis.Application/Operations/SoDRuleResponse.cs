using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SoDRuleResponse(
    Guid Id,
    string Code,
    string Name,
    string Description,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? FirstTechnicalRoleId,
    Guid? SecondTechnicalRoleId,
    Guid? FirstTechnicalPermissionId,
    Guid? SecondTechnicalPermissionId,
    string IncompatibilityType,
    string DefinitionSource,
    Guid? SuggestedBySecurityMatrixVersionId,
    string Severity,
    bool RequiresAccessException,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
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
    public string? TechnicalPlatformName { get; init; }
    public string? TechnicalPlatformCode { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
}
