using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OrganizationUnitPositionDefinition(Guid PositionId, IReadOnlyList<Guid> LaborRoleIds);
