using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitPositionResponse(
    Guid Id,
    Guid OrganizationUnitId,
    Guid PositionId,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    byte[] RowVersion
);
