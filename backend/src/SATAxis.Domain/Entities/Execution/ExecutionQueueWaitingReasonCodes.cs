namespace SATAxis.Domain.Entities;

public static class ExecutionQueueWaitingReasonCodes
{
    public const string ResourceBusy = "ResourceBusy";
    public const string ParentExecutionPending = "ParentExecutionPending";
    public const string ModelDependencyPending = "ModelDependencyPending";
    public const string PredecessorPending = "PredecessorPending";
    public const string StateConflict = "StateConflict";
    public const string ExternalIdentityPending = "ExternalIdentityPending";
    public const string ExternalObservationPending = "ExternalObservationPending";
}
