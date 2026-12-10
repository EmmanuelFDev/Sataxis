using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.TechnicalAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutTechnicalRoleRelationRequest
{
    [JsonRequired] public Guid ContributingTechnicalRoleId { get; init; }
    public TechnicalRoleRelationModel ToModel() => new(ContributingTechnicalRoleId);
    public static PutTechnicalRoleRelationRequest From(TechnicalRoleRelationModel value) => new()
        { ContributingTechnicalRoleId = value.ContributingTechnicalRoleId };
}
