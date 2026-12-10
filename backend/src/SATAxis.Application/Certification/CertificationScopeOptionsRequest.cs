using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;

namespace SATAxis.Application.Certification;

public sealed record CertificationScopeOptionsRequest(
    string Type,
    string? Search,
    int Page,
    int PageSize,
    IReadOnlyList<CertificationScopeDimension>? PreviousDimensions
);
