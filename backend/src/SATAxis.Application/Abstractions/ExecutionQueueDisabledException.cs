namespace SATAxis.Application.Abstractions;

public sealed class ExecutionQueueDisabledException : InvalidOperationException
{
    public ExecutionQueueDisabledException(
        string queueName
    )
        : base($"La cola batch '{queueName}' está deshabilitada. Actívela en Configuración → Worker y colas antes de solicitar la operación.")
    {
        QueueName = queueName;
    }

    public string QueueName { get; }
}
