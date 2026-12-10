namespace SATAxis.Application.Operations;

public sealed record ManualBusinessActionExecutionResult(string Message, Guid? AccessRemediationTaskId = null,
    Guid? ExecutionQueueItemId = null, int GeneratedTasks = 0);
