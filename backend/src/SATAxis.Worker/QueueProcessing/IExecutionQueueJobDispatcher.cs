using System.Text.Json;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

public interface IExecutionQueueJobDispatcher
{
    Task<CompleteExecutionQueueItemRequest> ProcessAsync(
        ExecutionQueueItemDto item,
        IExecutionQueueJobRuntime runtime,
        CancellationToken cancellationToken
    );
}
