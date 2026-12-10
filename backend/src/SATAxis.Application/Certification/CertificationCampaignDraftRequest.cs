using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignDraftRequest(
    Guid? RequestId,
    CertificationScopeDefinition? ScopeDefinition,
    [MaxLength(256, ErrorMessage = "El nombre admite hasta 256 caracteres.")] string? CampaignName,
    string? Description,
    Guid? OwnerPersonId,
    string? DueDate,
    string? ExecutionMode,
    string? StartAt,
    string? ScheduleType,
    string? RecurrenceFrequency,
    string? RecurrenceWeekDay,
    string? RecurrenceDayMode,
    int? RecurrenceDayOfMonth,
    string? RecurrenceWeekOrdinal,
    int? RecurrenceMonthInterval,
    int? RecurrenceMonth,
    string? RecurrenceStartLocal,
    string? RecurrenceEndLocalDate,
    int? RecurrenceMaxOccurrences,
    string? RemediationMode,
    string? RowVersion,
    string? OperationReason = null
);
