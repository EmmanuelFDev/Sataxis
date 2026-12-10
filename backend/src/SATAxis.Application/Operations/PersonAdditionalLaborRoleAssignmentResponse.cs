using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record PersonAdditionalLaborRoleAssignmentResponse(
    Guid Id,
    Guid PersonId,
    Guid LaborRoleId,
    Guid? PersonOrganizationalAssignmentId,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    string AssignmentSource,
    Guid? SourceMatrixVersionId,
    string AssignmentReason,
    string Status,
    string Notes,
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
