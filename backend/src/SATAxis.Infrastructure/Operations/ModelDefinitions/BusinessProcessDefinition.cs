using System.Text.Json.Serialization;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record BusinessProcessDefinition(
    [property: JsonRequired] Guid? CompanyId,
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Description,
    [property: JsonRequired] string Status);
