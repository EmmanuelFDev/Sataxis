using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Certification;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutCertificationCampaignScheduleRequest : PutRequest
{
    [JsonRequired] public string? StartAt { get; init; }
    [JsonRequired] public string? RecurrenceFrequency { get; init; }
    [JsonRequired] public string? RecurrenceWeekDay { get; init; }
    [JsonRequired] public string? RecurrenceDayMode { get; init; }
    [JsonRequired] public int? RecurrenceDayOfMonth { get; init; }
    [JsonRequired] public string? RecurrenceWeekOrdinal { get; init; }
    [JsonRequired] public int? RecurrenceMonthInterval { get; init; }
    [JsonRequired] public int? RecurrenceMonth { get; init; }
    [JsonRequired] public string? RecurrenceStartLocal { get; init; }
    [JsonRequired] public string? RecurrenceEndLocalDate { get; init; }
    [JsonRequired] public int? RecurrenceMaxOccurrences { get; init; }
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? Reason { get; init; }
}
