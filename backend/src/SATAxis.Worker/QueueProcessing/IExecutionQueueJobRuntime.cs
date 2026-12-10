using System.Text.Json;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

public interface IExecutionQueueJobRuntime
{
    CancellationToken Token { get; }
    Task UpdateProgressAsync(
        int? percent,
        long? current,
        long? total,
        string message,
        CancellationToken cancellationToken,
        string? checkpointToken = null
    );
    Task EnsureCanContinueAsync(
        CancellationToken cancellationToken
    );
}
