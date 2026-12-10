namespace SATAxis.Application.Certification;

public sealed record CertificationAgileRoleContext(
    long AssignmentId,
    long AgileRoleId,
    string AgileRoleCode,
    string AgileRoleName,
    string StructureType,
    long StructureId,
    string StructureCode,
    string StructureName,
    long? TribeId,
    string TribeCode,
    string TribeName
);
