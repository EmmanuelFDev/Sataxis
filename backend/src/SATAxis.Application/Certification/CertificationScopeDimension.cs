using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;

namespace SATAxis.Application.Certification;

public sealed record CertificationScopeDimension(
    string Type,
    IReadOnlyList<Guid>? Ids,
    bool IncludeDescendants = true
)
{
    [JsonIgnore]
    public IReadOnlyList<long> InternalIds { get; init; } = Array.Empty<long>();
}
