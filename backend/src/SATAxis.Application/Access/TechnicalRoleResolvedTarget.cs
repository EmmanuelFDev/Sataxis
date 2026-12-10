using System.Security.Cryptography;
using System.Text;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Access;

public sealed record TechnicalRoleResolvedTarget(
    string TargetKind,
    long TargetId,
    IReadOnlyList<IReadOnlyList<TechnicalRoleResolutionStep>> Paths
);
