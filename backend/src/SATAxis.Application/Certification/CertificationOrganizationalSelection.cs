using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CertificationOrganizationalSelection(
    bool All,
    IReadOnlyList<CertificationOrganizationalDimension>? Dimensions = null
);
