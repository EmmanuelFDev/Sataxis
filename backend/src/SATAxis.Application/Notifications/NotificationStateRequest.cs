using System.Text.Json.Serialization;

namespace SATAxis.Application.Notifications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NotificationStateRequest([property: JsonRequired] bool Value);
