using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SavePersonAdditionalLaborRoleAssignmentRequest(
    Guid PersonId,
    Guid LaborRoleId,
    Guid? PersonOrganizationalAssignmentId,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    string AssignmentSource,
    Guid? SourceMatrixVersionId,
    string AssignmentReason,
    string Status,
    string Notes
);
