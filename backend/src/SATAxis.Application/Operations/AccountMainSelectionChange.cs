using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountMainSelectionChange(
    [property: JsonRequired] bool IsMainAccount,
    [property: JsonRequired] Guid? CurrentMainAccountId,
    [property: JsonRequired] Guid? CurrentMainAccountRevision);
