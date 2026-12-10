using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public sealed record SecurityMatrixResponse(
    Guid Id,
    Guid MatrixGroupId,
    string MatrixGroupCode,
    string Code,
    string Name,
    string Description,
    string MatrixType,
    string Status,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? OrganizationUnitId,
    Guid? OwnerPersonId,
    Guid? CurrentVersionId,
    Guid? PublishedVersionId,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset? EffectiveTo,
    bool IsBaseline,
    string Notes,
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
    public bool EditingDraft { get; init; }
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
