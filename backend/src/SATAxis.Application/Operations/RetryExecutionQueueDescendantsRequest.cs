namespace SATAxis.Application.Operations;

public sealed record RetryExecutionQueueDescendantsRequest(string RootRowVersion,
    IReadOnlyList<ExecutionQueueRetryTargetDto> Targets, string Reason);
