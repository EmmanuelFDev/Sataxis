using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutWorkerSettingsRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Range(1, 32, ErrorMessage = "Los hilos del Worker deben estar entre 1 y 32.")]
    public int Threads { get; init; }
    [JsonRequired, Range(1, 300, ErrorMessage = "El intervalo debe estar entre 1 y 300 segundos.")]
    public int PollIntervalSeconds { get; init; }
    [JsonRequired, Range(1, 240, ErrorMessage = "El bloqueo debe estar entre 1 y 240 minutos.")]
    public int LockMinutes { get; init; }
    [JsonRequired, Required(ErrorMessage = "Debe indicar el nivel de registro.")]
    public string LogLevel { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "Debe indicar la configuración de todas las colas.")]
    public IReadOnlyList<PutWorkerQueueSettingsRequest> Queues { get; init; } = [];

    public static PutWorkerSettingsRequest From(WorkerRuntimeSettingsDto value) => new()
    {
        Threads = value.Threads, PollIntervalSeconds = value.PollIntervalSeconds, LockMinutes = value.LockMinutes,
        LogLevel = value.LogLevel, Queues = value.Queues.OrderBy(queue => queue.QueueName, StringComparer.Ordinal)
            .Select(PutWorkerQueueSettingsRequest.From).ToArray(), RowVersion = value.RowVersion
    };

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!new[] { "Trace", "Debug", "Information", "Warning", "Error", "Critical", "None" }.Contains(LogLevel))
            yield return new ValidationResult("El nivel de registro no está admitido.", [nameof(LogLevel)]);
        if (Queues is null) yield break;
        if (Queues.Count != ExecutionQueueNames.All.Count || Queues.Any(queue => queue is null)
            || !Queues.Select(queue => queue.QueueName).OrderBy(name => name, StringComparer.Ordinal)
                .SequenceEqual(ExecutionQueueNames.All.OrderBy(name => name, StringComparer.Ordinal)))
        {
            yield return new ValidationResult("Debe indicar cada cola vigente una sola vez, sin nombres desconocidos.", [nameof(Queues)]);
            yield break;
        }
        foreach (var queue in Queues)
        {
            var errors = new List<ValidationResult>();
            Validator.TryValidateObject(queue, new ValidationContext(queue), errors, true);
            foreach (var error in errors) yield return error;
        }
        if (!Queues.Any(queue => queue.Enabled))
            yield return new ValidationResult("Debe mantener al menos una cola habilitada; para detener el procesamiento utilice Pausar.", [nameof(Queues)]);
    }
}
