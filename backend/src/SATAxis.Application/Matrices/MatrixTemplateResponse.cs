using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public sealed record MatrixTemplateResponse(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string MatrixType,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    bool DeletionPending,
    Guid? DeletionTaskId,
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
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public IReadOnlyList<MatrixTemplateFieldDefinition> Fields { get; init; } = [];
}
