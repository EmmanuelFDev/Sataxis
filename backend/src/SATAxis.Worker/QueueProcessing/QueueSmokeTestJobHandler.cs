using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

/// <summary>
/// Trabajo no destructivo utilizado por instalación, diagnóstico y soporte para
/// comprobar que una cola concreta es reclamada y ejecutada por SATAxisWorker.
/// </summary>
public sealed class QueueSmokeTestJobHandler : IExecutionQueueJobHandler
{
    public bool IsFallback => false;

    public bool CanHandle(
        string jobType
    )
    {
        return string.Equals(jobType, ExecutionQueueSystemJobTypes.QueueSmokeTest, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        await context.UpdateProgressAsync(50, 1, 2, $"Cola {context.Item.QueueName} reclamada por {context.Item.LockedByWorkerName}", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        await context.UpdateProgressAsync(100, 2, 2, "Prueba operativa de cola completada", cancellationToken);

        return new
        {
            success = true,
            queue = context.Item.QueueName,
            worker = context.Item.LockedByWorkerName,
            correlationId = context.Item.CorrelationId,
            utc = DateTimeOffset.UtcNow
        };
    }
}
