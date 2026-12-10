using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;

namespace SATAxis.Application.Certification;

public sealed record CertificationResolvedScope(
    IReadOnlyList<long> PersonIds,
    IReadOnlyList<long> AccountIds,
    IReadOnlyList<long> TechnicalPlatformIds,
    IReadOnlyList<long> BusinessApplicationIds,
    IReadOnlyList<long> RoleIds,
    IReadOnlyList<long> PermissionIds,
    IReadOnlyList<long> ConnectorIds,
    IReadOnlyList<CertificationScopeDimension> Dimensions,
    string Summary
);
