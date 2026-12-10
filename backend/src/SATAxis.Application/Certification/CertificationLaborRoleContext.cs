namespace SATAxis.Application.Certification;

public sealed record CertificationLaborRoleContext(
    long LaborRoleId,
    string Code,
    string Name,
    IReadOnlyList<CertificationLaborRoleOrigin> Origins
);
