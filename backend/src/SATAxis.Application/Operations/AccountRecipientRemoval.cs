using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccountRecipientRemoval(
    [property: JsonRequired] Guid BusinessApplicationId,
    [property: JsonRequired] Guid ConnectorId,
    [property: JsonRequired] byte[] RowVersion);
