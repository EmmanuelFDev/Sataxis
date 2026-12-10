namespace SATAxis.Application.Batch;

/// <summary>
/// Caso de uso completo para ejecutar un proceso programado. La capa batch no
/// manipula tablas ni entidades de persistencia.
/// </summary>
public interface IScheduledJobExecutionProcessor
{
    Task<ScheduledJobExecutionResult> ExecuteAsync(
        ScheduledJobExecutionRequest request,
        CancellationToken cancellationToken = default
    );

}
