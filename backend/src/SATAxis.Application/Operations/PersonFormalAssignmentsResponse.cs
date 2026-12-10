namespace SATAxis.Application.Operations;

public sealed record PersonFormalAssignmentsResponse(
    Guid PersonId,
    IReadOnlyList<PersonOrganizationalAssignmentDetailItem> OrganizationalAssignments,
    IReadOnlyList<PersonAdditionalLaborRoleAssignmentDetailItem> LaborRoleAssignments
);
