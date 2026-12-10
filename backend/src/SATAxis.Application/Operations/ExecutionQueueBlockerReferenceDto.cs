namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueBlockerReferenceDto(
    Guid Id,
    string JobType,
    string OperationType,
    string Status,
    long? EntitySequence,
    int Depth,
    bool IsRootCause,
    bool IsActionableAccessChangeTask
)
{
    public ExecutionQueueTaskReferenceDto? OperationalTask { get; init; }
    public int DirectDependentCount { get; init; }

    public string CancellationImpact { get; init; } = string.Empty;
}
