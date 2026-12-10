using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationEffectiveCapabilitySnapshot(
    long TechnicalPermissionId,
    string Code,
    string Name,
    string Criticality,
    IReadOnlyList<IReadOnlyList<CertificationTechnicalRolePathStep>> Paths
);
