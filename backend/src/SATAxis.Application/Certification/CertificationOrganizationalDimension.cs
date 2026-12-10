using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CertificationOrganizationalDimension(
    string Type,
    IReadOnlyList<Guid>? IncludedIds,
    IReadOnlyList<Guid>? ExcludedIds = null,
    bool IncludeDescendants = false
)
{
    [JsonIgnore]
    public IReadOnlyList<long> InternalIncludedIds { get; init; } = Array.Empty<long>();

    [JsonIgnore]
    public IReadOnlyList<long> InternalExcludedIds { get; init; } = Array.Empty<long>();
}
