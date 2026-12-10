namespace SATAxis.Worker.QueueProcessing;

public sealed class UnsupportedQueueJobHandler : IExecutionQueueJobHandler
{
    public bool IsFallback => true;

    public bool CanHandle(
        string jobType
    )
    {
        return true;
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var message = $"No existe handler productivo registrado para el tipo de trabajo '{context.Item.JobType}'.";
        await context.UpdateProgressAsync(0, 0, 0, message, cancellationToken);
        throw new InvalidOperationException(message);
    }
}
