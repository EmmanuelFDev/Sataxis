namespace SATAxis.Application.Operations;

public static class ExecutionQueueDependencyWait
{
    public static bool IsPending(string jobType, string? resultJson) =>
        LogicalAccountAutomationResult.IsDependencyWait(jobType, resultJson)
        || PersonDeletionProgress.IsDependencyWait(jobType, resultJson);
}
