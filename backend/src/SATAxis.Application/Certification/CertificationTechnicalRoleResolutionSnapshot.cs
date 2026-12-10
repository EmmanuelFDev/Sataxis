using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationTechnicalRoleResolutionSnapshot(
    long RootTechnicalRoleId,
    string RootRoleCode,
    string RootRoleName,
    string OperationType,
    string ResolutionFingerprint,
    string TargetKind,
    long TargetId,
    IReadOnlyList<IReadOnlyList<CertificationTechnicalRolePathStep>> TargetPaths,
    IReadOnlyList<CertificationTechnicalRoleOperationSnapshot> RoleOperations,
    IReadOnlyList<string> Warnings
);
