using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutScheduledJobRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required(ErrorMessage = "Debe indicar el código del proceso."), MaxLength(450, ErrorMessage = "El código admite hasta 450 caracteres.")]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "Debe indicar el nombre del proceso.")]
    [MaxLength(256, ErrorMessage = "El nombre admite hasta 256 caracteres.")]
    public string Name { get; init; } = string.Empty;
    [MaxLength(128, ErrorMessage = "El campo admite hasta 128 caracteres.")] [JsonRequired, Required(ErrorMessage = "Debe indicar el tipo de proceso.")]
    public string JobType { get; init; } = string.Empty;
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required(ErrorMessage = "Debe indicar el tipo de programación.")]
    public string ScheduleType { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La expresión cron no puede ser nula.")]
    public string CronExpression { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "Debe indicar los parámetros del proceso.")]
    public string ParametersJson { get; init; } = "{}";
    [JsonRequired]
    public bool IsEnabled { get; init; }
    [JsonRequired, Required] public List<Guid> NotificationRecipientUserIds { get; init; } = [];

    public ScheduledJob ToEntity() => new()
    {
        Code = Code.Trim(), Name = Name.Trim(), JobType = JobType.Trim(), ScheduleType = ScheduleType.Trim(),
        CronExpression = CronExpression.Trim(), ParametersJson = ParametersJson.Trim(), IsEnabled = IsEnabled,
        RowVersion = RowVersion.ToArray()
        , NotificationRecipientUserIds = NotificationRecipientUserIds.Order().ToList()
    };

    public static PutScheduledJobRequest From(ScheduledJob value) => new()
    {
        Code = value.Code, Name = value.Name, JobType = value.JobType, ScheduleType = value.ScheduleType,
        CronExpression = value.CronExpression, ParametersJson = value.ParametersJson, IsEnabled = value.IsEnabled,
        RowVersion = value.RowVersion.ToArray()
        , NotificationRecipientUserIds = value.NotificationRecipientUserIds.ToList()
    };

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!new[] { "Manual", "Once", "Hourly", "Daily", "Weekly", "Monthly", "Quarterly", "Cron" }.Contains(ScheduleType))
            yield return new ValidationResult("El tipo de programación no está admitido.", [nameof(ScheduleType)]);
        if (ParametersJson is not null && !ValidParameters(ParametersJson))
            yield return new ValidationResult("Los parámetros deben ser un objeto JSON sin propiedades duplicadas.", [nameof(ParametersJson)]);
        if (NotificationRecipientUserIds is { } ids && (ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count))
            yield return new ValidationResult("Los destinatarios deben ser identificadores válidos y no repetidos.", [nameof(NotificationRecipientUserIds)]);
    }

    private static bool ValidParameters(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && Unique(document.RootElement);
        }
        catch (JsonException) { return false; }
    }

    private static bool Unique(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == value.EnumerateObject().Count()
            && value.EnumerateObject().All(property => Unique(property.Value)),
        JsonValueKind.Array => value.EnumerateArray().All(Unique),
        _ => true
    };
}
