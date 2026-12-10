namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueStatusCountDto(
    string Status,
    int Count
);
