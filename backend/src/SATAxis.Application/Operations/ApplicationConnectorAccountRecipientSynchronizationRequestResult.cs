namespace SATAxis.Application.Operations;

public sealed record ApplicationConnectorAccountRecipientSynchronizationRequestResult(
    Guid? AccessRemediationTaskId,
    string TaskNumber,
    Guid? ExecutionQueueItemId,
    bool Queued,
    string Message,
    AccessChangeTaskDto? GovernedTask = null
);
