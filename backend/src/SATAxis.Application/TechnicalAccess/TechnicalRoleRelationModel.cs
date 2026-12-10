using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalRoleRelationModel(
    Guid ContributingTechnicalRoleId,
    TechnicalAccessCatalogItem? Role = null
)
{
    [JsonIgnore]
    public long InternalContributingTechnicalRoleId { get; init; }
}
