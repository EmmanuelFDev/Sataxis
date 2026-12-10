using System.Security.Cryptography;
using System.Text;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Access;

public sealed record TechnicalRoleResolution(
    string OperationType,
    string ResolutionFingerprint,
    IReadOnlyList<long> RequestedRoleIds,
    IReadOnlyList<TechnicalRoleResolvedTarget> Targets,
    IReadOnlyList<TechnicalRoleEffectiveCapability> EffectiveCapabilities,
    IReadOnlyList<string> Warnings
);
