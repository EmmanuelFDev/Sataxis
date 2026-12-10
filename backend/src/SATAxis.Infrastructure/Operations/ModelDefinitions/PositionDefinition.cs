using System.Text.Json.Serialization;
using SATAxis.Application.Positions;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PositionDefinition(
    [property: JsonRequired] string Code, [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description, [property: JsonRequired] string? Criticality,
    [property: JsonRequired] string? Status, [property: JsonRequired] IReadOnlyList<Guid>? LaborRoleIds,
    [property: JsonRequired] Guid? ResponsiblePersonId)
{
    public static PositionDefinition From(SavePositionLaborRoleModelRequest value) =>
        new(value.Code, value.Name, value.Description, value.Criticality, value.Status, value.LaborRoleIds, value.ResponsiblePersonId);
    public SavePositionLaborRoleModelRequest ToRequest(string? rowVersion) =>
        new(Code, Name, Description, Criticality, Status, LaborRoleIds, rowVersion, null)
        { ResponsiblePersonId = ResponsiblePersonId };
}
