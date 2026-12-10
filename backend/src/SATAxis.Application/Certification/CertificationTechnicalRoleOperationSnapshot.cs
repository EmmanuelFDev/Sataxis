using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationTechnicalRoleOperationSnapshot(
    long TechnicalRoleId,
    string Code,
    string Name,
    string MaterializationMode,
    string EffectiveTargetScope,
    CertificationQueryOperationSnapshot QueryOperation
);
