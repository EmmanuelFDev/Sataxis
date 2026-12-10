using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PositionLaborRoleDefinition(
    [property: JsonRequired] Guid PositionId,
    [property: JsonRequired] Guid LaborRoleId,
    [property: JsonRequired] string Status)
{
    public static PositionLaborRoleDefinition From(SavePositionLaborRoleRequest value) =>
        new(value.PositionId, value.LaborRoleId, value.Status);
}
