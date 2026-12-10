using System.Text.Json;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

public sealed class ExecutionQueueJobContext
{
    private readonly IExecutionQueueJobRuntime _runtime;

    public ExecutionQueueJobContext(
        ExecutionQueueItemDto item,
        QueuePayload payload,
        IExecutionQueueJobRuntime runtime
    )
    {
        Item = item;
        Payload = payload;
        _runtime = runtime;
    }

    public ExecutionQueueItemDto Item { get; }
    public QueuePayload Payload { get; }
    public bool AuthoritativeResultCommitted { get; private set; }

    public void MarkAuthoritativeResultCommitted() => AuthoritativeResultCommitted = true;

    public Task UpdateProgressAsync(
        int? percent,
        long? current,
        long? total,
        string message,
        CancellationToken cancellationToken,
        string? checkpointToken = null
    )
    {
        return _runtime.UpdateProgressAsync(percent, current, total, message, cancellationToken, checkpointToken);
    }

    public Task EnsureCanContinueAsync(
        CancellationToken cancellationToken
    )
    {
        return AuthoritativeResultCommitted ? Task.CompletedTask : _runtime.EnsureCanContinueAsync(cancellationToken);
    }

    /// <summary>
    /// Propaga la cancelación administrativa mientras una lectura larga espera al origen.
    /// Espera su terminación antes de devolver el control; la pausa conserva el checkpoint normal.
    /// </summary>
    public async Task<T> RunWithCancellationControlAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = operation(operationCancellation.Token);
        try
        {
            while (!running.IsCompleted)
            {
                if (AuthoritativeResultCommitted) return await running;
                await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(1), operationCancellation.Token));
                if (running.IsCompleted) break;
                try
                {
                    await EnsureCanContinueAsync(operationCancellation.Token);
                }
                catch (ExecutionQueueControlRequestedException requested) when (!requested.Cancelled)
                {
                    // Una pausa se aplica en el checkpoint del handler, sin abortar la lectura actual.
                }
            }
            return await running;
        }
        catch
        {
            await operationCancellation.CancelAsync();
            try
            {
                var result = await running;
                if (AuthoritativeResultCommitted) return result;
            }
            catch { /* Conservar la causa del control o fallo original. */ }
            throw;
        }
        finally
        {
            await operationCancellation.CancelAsync();
        }
    }
}
