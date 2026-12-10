namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueBulkActionRequest(
    IReadOnlyList<Guid>? Ids,
    string? Action,
    string? Comment
);
