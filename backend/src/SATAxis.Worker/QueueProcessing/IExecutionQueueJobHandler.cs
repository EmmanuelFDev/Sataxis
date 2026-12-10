using System.Text.Json;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

public interface IExecutionQueueJobHandler
{
    bool IsFallback { get; }
    bool CanHandle(
        string jobType
    );
    Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    );
}
