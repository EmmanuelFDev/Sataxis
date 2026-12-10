using SATAxis.Domain.Entities;

namespace SATAxis.Application.Dashboard;

/// <summary>
/// Traduce estados persistidos a las etapas estables del tablero ejecutivo.
/// </summary>
public static class DashboardTaskPipelineFactory
{
    public static DashboardTaskPipeline CreateAccessOperations(
        IReadOnlyDictionary<string, long> statusCounts
    )
    {
        return Create(
            statusCounts,
            pendingStatuses:
            [
                AccessRemediationStatuses.Created,
                AccessRemediationStatuses.PendingApproval,
                AccessRemediationStatuses.Approved,
                AccessRemediationStatuses.PendingExecution
            ],
            runningStatuses: [AccessRemediationStatuses.Running],
            verifyingStatuses:
            [
                AccessRemediationStatuses.Executed,
                AccessRemediationStatuses.VerificationPending
            ],
            completedStatuses:
            [
                AccessRemediationStatuses.Verified,
                AccessRemediationStatuses.Closed
            ],
            failedStatuses: [AccessRemediationStatuses.Failed],
            cancelledOrRejectedStatuses:
            [
                AccessRemediationStatuses.Cancelled,
                AccessRemediationStatuses.Rejected
            ]
        );
    }

    public static DashboardTaskPipeline CreateModelChanges(
        IReadOnlyDictionary<string, long> statusCounts
    )
    {
        return Create(
            statusCounts,
            pendingStatuses:
            [
                ExecutionQueueStatuses.Paused,
                ExecutionQueueStatuses.Scheduled,
                ExecutionQueueStatuses.Queued,
                ExecutionQueueStatuses.Retry,
                ModelChangeRequestStatuses.Accepted,
                ModelChangeRequestStatuses.PendingApproval,
                ModelChangeRequestStatuses.PendingReason
            ],
            runningStatuses: [ExecutionQueueStatuses.Running],
            verifyingStatuses: [],
            completedStatuses: [ExecutionQueueStatuses.Completed, ModelChangeRequestStatuses.Applied],
            failedStatuses: [ExecutionQueueStatuses.Failed],
            cancelledOrRejectedStatuses:
            [
                ModelChangeRequestStatuses.Withdrawn,
                ExecutionQueueStatuses.Cancelled,
                ExecutionQueueStatuses.Rejected
            ]
        );
    }

    private static DashboardTaskPipeline Create(
        IReadOnlyDictionary<string, long> statusCounts,
        IReadOnlyCollection<string> pendingStatuses,
        IReadOnlyCollection<string> runningStatuses,
        IReadOnlyCollection<string> verifyingStatuses,
        IReadOnlyCollection<string> completedStatuses,
        IReadOnlyCollection<string> failedStatuses,
        IReadOnlyCollection<string> cancelledOrRejectedStatuses
    )
    {
        var total = statusCounts.Values.Sum();
        var completed = Sum(statusCounts, completedStatuses);
        var completionPercentage = total == 0
            ? 0
            : (int)Math.Round(completed * 100d / total);

        return new DashboardTaskPipeline(
            Total: total,
            Pending: Sum(statusCounts, pendingStatuses),
            Running: Sum(statusCounts, runningStatuses),
            Verifying: Sum(statusCounts, verifyingStatuses),
            Completed: completed,
            Failed: Sum(statusCounts, failedStatuses),
            CancelledOrRejected: Sum(statusCounts, cancelledOrRejectedStatuses),
            CompletionPercentage: Math.Clamp(completionPercentage, 0, 100)
        );
    }

    private static long Sum(
        IReadOnlyDictionary<string, long> statusCounts,
        IEnumerable<string> statuses
    )
    {
        return statuses.Sum(status => statusCounts.GetValueOrDefault(status));
    }
}
