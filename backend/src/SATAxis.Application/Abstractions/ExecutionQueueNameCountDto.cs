namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueNameCountDto(
    string QueueName,
    string Status,
    int Count
);
