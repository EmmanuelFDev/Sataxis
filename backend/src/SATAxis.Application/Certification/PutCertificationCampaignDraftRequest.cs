using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Certification;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutCertificationCampaignDraftRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required] public CertificationScopeDefinition ScopeDefinition { get; set; } = null!;
    [MaxLength(256, ErrorMessage = "El nombre admite hasta 256 caracteres.")]
    [JsonRequired, Required] public string CampaignName { get; set; } = string.Empty;
    [JsonRequired] public string? Description { get; set; }
    [JsonRequired, Required] public Guid? OwnerPersonId { get; set; }
    [JsonRequired, Required, RegularExpression("RunNow|ScheduleOnce|Recurring")]
    public string ExecutionMode { get; set; } = "RunNow";
    [JsonRequired] public string? StartAt { get; set; }
    [JsonRequired] public string? RecurrenceFrequency { get; set; }
    [JsonRequired] public string? RecurrenceWeekDay { get; set; }
    [JsonRequired] public string? RecurrenceDayMode { get; set; }
    [JsonRequired] public int? RecurrenceDayOfMonth { get; set; }
    [JsonRequired] public string? RecurrenceWeekOrdinal { get; set; }
    [JsonRequired] public int? RecurrenceMonthInterval { get; set; }
    [JsonRequired] public int? RecurrenceMonth { get; set; }
    [JsonRequired] public string? RecurrenceStartLocal { get; set; }
    [JsonRequired] public string? RecurrenceEndLocalDate { get; set; }
    [JsonRequired] public int? RecurrenceMaxOccurrences { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ExecutionMode != "ScheduleOnce" && StartAt is not null)
            yield return new ValidationResult("La fecha de programación única sólo corresponde al modo Programar una vez.", [nameof(StartAt)]);
        if (ExecutionMode != "Recurring" && (RecurrenceFrequency is not null || RecurrenceWeekDay is not null
            || RecurrenceDayMode is not null || RecurrenceDayOfMonth is not null || RecurrenceWeekOrdinal is not null
            || RecurrenceMonthInterval is not null || RecurrenceMonth is not null || RecurrenceStartLocal is not null
            || RecurrenceEndLocalDate is not null || RecurrenceMaxOccurrences is not null))
            yield return new ValidationResult("Los parámetros de recurrencia sólo corresponden al modo Recurrente.", [nameof(ExecutionMode)]);
    }
}
