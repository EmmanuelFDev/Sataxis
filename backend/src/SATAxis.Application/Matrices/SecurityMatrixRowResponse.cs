using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public sealed record SecurityMatrixRowResponse(
    Guid SecurityMatrixVersionId,
    int RowNumber,
    Guid? PersonId,
    Guid? AccountId,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? OrganizationUnitId,
    Guid? PositionId,
    Guid? TechnicalAccessResourceId,
    Guid? TechnicalRoleId,
    Guid? TechnicalPermissionId,
    string ExpectedAccessType,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    string SourceFile,
    string SourceSheet,
    string MatrixPattern,
    string DynamicValuesJson,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    byte[] RowVersion
);
