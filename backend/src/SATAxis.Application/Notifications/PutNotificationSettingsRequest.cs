using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Notifications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutNotificationSettingsRequest : PutRequest
{
    [JsonRequired] public Guid? GeneralTechnicalOwnerPersonId { get; set; }
    [JsonRequired, Range(1, 3650)] public int RetentionDays { get; set; }
}
