using SATAxis.Application.Dashboard;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class DashboardTaskPipelineFactoryTests
{
    [Fact]
    public void CreateAccessOperations_GroupsEveryOperationalStage()
    {
        var counts = new Dictionary<string, long>
        {
            [AccessRemediationStatuses.Created] = 1,
            [AccessRemediationStatuses.PendingApproval] = 2,
            [AccessRemediationStatuses.Approved] = 3,
            [AccessRemediationStatuses.PendingExecution] = 4,
            [AccessRemediationStatuses.Running] = 5,
            [AccessRemediationStatuses.Executed] = 6,
            [AccessRemediationStatuses.VerificationPending] = 7,
            [AccessRemediationStatuses.Verified] = 8,
            [AccessRemediationStatuses.Closed] = 9,
            [AccessRemediationStatuses.Failed] = 10,
            [AccessRemediationStatuses.Cancelled] = 11,
            [AccessRemediationStatuses.Rejected] = 12
        };

        var pipeline = DashboardTaskPipelineFactory.CreateAccessOperations(counts);

        Assert.Equal(78, pipeline.Total);
        Assert.Equal(10, pipeline.Pending);
        Assert.Equal(5, pipeline.Running);
        Assert.Equal(13, pipeline.Verifying);
        Assert.Equal(17, pipeline.Completed);
        Assert.Equal(10, pipeline.Failed);
        Assert.Equal(23, pipeline.CancelledOrRejected);
        Assert.Equal(22, pipeline.CompletionPercentage);
    }

    [Fact]
    public void CreateModelChanges_CombinesDirectApplicationsAndWorkerWithoutRepeatingCommonStatuses()
    {
        var pipeline = DashboardTaskPipelineFactory.CreateModelChanges(new Dictionary<string, long>
        {
            [ModelChangeRequestStatuses.PendingReason] = 1, [ModelChangeRequestStatuses.PendingApproval] = 2,
            [ModelChangeRequestStatuses.Accepted] = 1, [ModelChangeRequestStatuses.Applied] = 4,
            [ModelChangeRequestStatuses.Withdrawn] = 1, [ModelChangeRequestStatuses.Rejected] = 2,
            [ModelChangeRequestStatuses.Failed] = 3, [ExecutionQueueStatuses.Completed] = 2,
            [ExecutionQueueStatuses.Scheduled] = 1
        });
        Assert.Equal(17, pipeline.Total);
        Assert.Equal(5, pipeline.Pending);
        Assert.Equal(6, pipeline.Completed);
        Assert.Equal(3, pipeline.CancelledOrRejected);
        Assert.Equal(3, pipeline.Failed);
    }

    [Fact]
    public void CreateModelChanges_UsesGovernedQueueStagesWithoutInventingVerification()
    {
        var counts = new Dictionary<string, long>
        {
            [ExecutionQueueStatuses.Paused] = 1,
            [ExecutionQueueStatuses.Scheduled] = 2,
            [ExecutionQueueStatuses.Queued] = 3,
            [ExecutionQueueStatuses.Retry] = 4,
            [ExecutionQueueStatuses.Running] = 5,
            [ExecutionQueueStatuses.Completed] = 15,
            [ExecutionQueueStatuses.Failed] = 6,
            [ExecutionQueueStatuses.Cancelled] = 7,
            [ExecutionQueueStatuses.Rejected] = 8
        };

        var pipeline = DashboardTaskPipelineFactory.CreateModelChanges(counts);

        Assert.Equal(51, pipeline.Total);
        Assert.Equal(10, pipeline.Pending);
        Assert.Equal(5, pipeline.Running);
        Assert.Equal(0, pipeline.Verifying);
        Assert.Equal(15, pipeline.Completed);
        Assert.Equal(6, pipeline.Failed);
        Assert.Equal(15, pipeline.CancelledOrRejected);
        Assert.Equal(29, pipeline.CompletionPercentage);
    }
}
