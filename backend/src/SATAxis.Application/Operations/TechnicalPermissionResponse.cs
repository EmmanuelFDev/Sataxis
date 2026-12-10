using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record TechnicalPermissionResponse(
    Guid Id,
    string Code,
    string Name,
    Guid BusinessApplicationId,
    Guid ConnectorId,
    Guid TechnicalAccessResourceId,
    string Action,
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
    public Guid? AccessMechanismId { get; init; }
    public string AccessRight { get; init; } = "";
}
