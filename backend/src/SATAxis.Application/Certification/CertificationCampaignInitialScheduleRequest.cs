using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Certification;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CertificationCampaignInitialScheduleRequest : PutRequest
{
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? Reason { get; init; }
    public string? StartAt { get; init; }
    public string? RecurrenceFrequency { get; init; }
    public string? RecurrenceWeekDay { get; init; }
    public string? RecurrenceDayMode { get; init; }
    public int? RecurrenceDayOfMonth { get; init; }
    public string? RecurrenceWeekOrdinal { get; init; }
    public int? RecurrenceMonthInterval { get; init; }
    public int? RecurrenceMonth { get; init; }
    public string? RecurrenceStartLocal { get; init; }
    public string? RecurrenceEndLocalDate { get; init; }
    public int? RecurrenceMaxOccurrences { get; init; }
}
