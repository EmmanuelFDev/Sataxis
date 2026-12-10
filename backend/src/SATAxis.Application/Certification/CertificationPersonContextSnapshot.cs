namespace SATAxis.Application.Certification;

public sealed record CertificationPersonContextSnapshot(
    long PersonId,
    Guid PersonPublicId,
    long? CompanyId,
    string PersonName,
    string EmployeeNumber,
    DateTimeOffset CapturedAt,
    IReadOnlyList<CertificationFormalAssignmentContext> FormalAssignments,
    IReadOnlyList<CertificationLaborRoleContext> LaborRoles,
    IReadOnlyList<CertificationAgileRoleContext> AgileRoles
);
