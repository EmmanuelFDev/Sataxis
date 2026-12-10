using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Abstractions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutWorkerQueueSettingsRequest
{
    [JsonRequired, Required(ErrorMessage = "Debe indicar el nombre de la cola.")]
    public string QueueName { get; init; } = string.Empty;
    [JsonRequired]
    public bool Enabled { get; init; }
    [JsonRequired, Range(1, 32, ErrorMessage = "La concurrencia debe estar entre 1 y 32.")]
    public int MaxConcurrency { get; init; }
    [JsonRequired, Range(1, 1000, ErrorMessage = "La prioridad debe estar entre 1 y 1000.")]
    public int PriorityWeight { get; init; }
    [JsonRequired, Range(1, 20, ErrorMessage = "Los intentos deben estar entre 1 y 20.")]
    public int MaxAttempts { get; init; }
    [JsonRequired, Range(1, 86400, ErrorMessage = "La espera entre intentos debe estar entre 1 y 86400 segundos.")]
    public int RetryDelaySeconds { get; init; }
    [JsonRequired, Range(1, 1440, ErrorMessage = "El tiempo máximo debe estar entre 1 y 1440 minutos.")]
    public int TimeoutMinutes { get; init; }

    public WorkerQueueSettingDto ToDto() => new(QueueName, Enabled, MaxConcurrency, PriorityWeight, MaxAttempts, RetryDelaySeconds, TimeoutMinutes);
    public static PutWorkerQueueSettingsRequest From(WorkerQueueSettingDto value) => new()
    {
        QueueName = value.QueueName, Enabled = value.Enabled, MaxConcurrency = value.MaxConcurrency,
        PriorityWeight = value.PriorityWeight, MaxAttempts = value.MaxAttempts, RetryDelaySeconds = value.RetryDelaySeconds,
        TimeoutMinutes = value.TimeoutMinutes
    };
}
