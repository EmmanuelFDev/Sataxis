namespace SATAxis.Application.Operations;

public sealed record ApplyAccessRemediationTasksRequest(
    IReadOnlyList<Guid>? Ids,
    string? OperationReason = null
);
