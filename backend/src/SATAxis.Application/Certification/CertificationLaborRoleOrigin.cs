namespace SATAxis.Application.Certification;

public sealed record CertificationLaborRoleOrigin(
    string Type,
    long SourceId,
    string SourceName
);
