using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record PositionLaborRoleResponse(
    Guid Id,
    Guid PositionId,
    Guid LaborRoleId,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    bool ModelChangePending,
    Guid? ModelChangeTaskId,
    byte[] RowVersion
);
