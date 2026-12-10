using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PrepareAccountRecipientsRequest(Guid ConnectorId, IReadOnlyList<Guid> ApplicationIds);
