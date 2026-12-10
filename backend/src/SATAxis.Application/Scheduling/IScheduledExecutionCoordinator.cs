namespace SATAxis.Application.Scheduling;

/// <summary>
/// Caso de uso que detecta ejecuciones programadas vencidas y las publica en
/// la cola batch. El Worker solamente orquesta este contrato; la persistencia
/// concreta pertenece a Infrastructure.
/// </summary>
public interface IScheduledExecutionCoordinator
{
    Task<int> EnqueueDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    );
}
