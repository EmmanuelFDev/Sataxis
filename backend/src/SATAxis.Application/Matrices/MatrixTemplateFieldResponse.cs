using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public sealed record MatrixTemplateFieldResponse(
    Guid MatrixTemplateId,
    string InternalName,
    string DisplayName,
    string FieldType,
    bool IsRequired,
    int SortOrder,
    string Description,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    byte[] RowVersion
)
{
    public bool IsProposed { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
