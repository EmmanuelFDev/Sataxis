using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record TechnicalRoleResponse(
    Guid Id,
    string Code,
    string Name,
    string MaterializationMode,
    string DefaultTargetScope,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? ConnectorId,
    Guid? TechnicalAccessResourceId,
    string Description,
    string Criticality,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBySysUserPublicId,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBySysUserPublicId,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBySysUserPublicId,
    bool IsDeleted,
    byte[] RowVersion
)
{
    public string Action { get; init; } = string.Empty;
    public string AccessRight { get; init; } = string.Empty;
    public Guid? AccessMechanismId { get; init; }
}
