using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationTechnicalRolePathStep(
    long TechnicalRoleId,
    string Code,
    string Name,
    string? RelationKindToNext
);
