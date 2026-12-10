using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalRoleResolutionPreviewModel(
    string OperationType,
    string ResolutionFingerprint,
    IReadOnlyList<TechnicalRoleResolutionPreviewTargetModel> PhysicalTargets,
    IReadOnlyList<TechnicalRoleResolutionPreviewCapabilityModel> EffectiveCapabilities,
    int ImpactedPeople,
    int ImpactedAccounts,
    IReadOnlyList<string> Warnings
);
