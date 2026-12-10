namespace SATAxis.Application.Certification;

public sealed record CertificationFormalAssignmentContext(
    long AssignmentId,
    bool IsPrimary,
    long PositionId,
    string PositionCode,
    string PositionName,
    IReadOnlyList<CertificationOrganizationUnitSegment> OrganizationPath
);
