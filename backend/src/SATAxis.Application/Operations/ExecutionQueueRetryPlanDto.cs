namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueRetryPlanDto(Guid RootId, string RootRowVersion,
    int FailedCount, IReadOnlyList<ExecutionQueueRetryTargetDto> Targets,
    IReadOnlyList<string> BlockReasons)
{
    public int BlockedCount => FailedCount - Targets.Count;
}
