using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CreateScheduledJobRequest
{
    [JsonRequired, Required, MaxLength(450)] public string Code { get; init; } = string.Empty;
    [MaxLength(256, ErrorMessage = "El nombre admite hasta 256 caracteres.")]
    [JsonRequired, Required] public string Name { get; init; } = string.Empty;
    [MaxLength(128, ErrorMessage = "El campo admite hasta 128 caracteres.")] [JsonRequired, Required] public string JobType { get; init; } = string.Empty;
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required] public string ScheduleType { get; init; } = string.Empty;
    [JsonRequired] public string CronExpression { get; init; } = string.Empty;
    [JsonRequired, Required] public string ParametersJson { get; init; } = "{}";
    [JsonRequired] public bool IsEnabled { get; init; }
    public DateTimeOffset? NextRunAt { get; init; }
    public List<Guid> NotificationRecipientUserIds { get; init; } = [];
    [MaxLength(OperationReasonRules.MaximumLength)] public string? OperationReason { get; init; }

    public ScheduledJob ToEntity() => new()
    {
        Code = Code, Name = Name, JobType = JobType, ScheduleType = ScheduleType,
        CronExpression = CronExpression, ParametersJson = ParametersJson,
        IsEnabled = IsEnabled, NextRunAt = NextRunAt,
        NotificationRecipientUserIds = NotificationRecipientUserIds.ToList()
    };
}
