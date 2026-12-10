using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class GovernedSummaryLargeFrontierSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LargeDescendantFrontierRemainsResponsiveWhileUnrelatedTransactionIsOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long rootId;
        await using (var seed = fixture.CreateContext())
        {
            var root = new ExecutionQueueItem
            {
                JobType = ExecutionQueueTypes.AgileRoleModelApplication,
                EntityType = nameof(AgileRole), Status = ExecutionQueueStatuses.Completed
            };
            seed.Add(root);
            await seed.SaveChangesAsync();
            rootId = root.Id;
            var children = Enumerable.Range(0, 1500).Select(_ => new ExecutionQueueItem
            {
                JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Completed
            }).ToArray();
            seed.AddRange(children);
            await seed.SaveChangesAsync();
            seed.AddRange(children.Select((child, index) => new ExecutionQueueItem
            {
                JobType = ExecutionQueueTypes.AccessRemediationExecution,
                ParentExecutionQueueItemId = child.Id,
                Status = index == 0 ? ExecutionQueueStatuses.Queued : ExecutionQueueStatuses.Completed
            }));
            seed.AddRange(
                new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id, IsDeleted = true },
                new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id, JobType = ExecutionQueueTypes.Notification });
            await seed.SaveChangesAsync();
        }

        await using var writer = fixture.CreateContext();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = SataxisEfTransaction.ExecuteAsync(writer, async ct =>
        {
            writer.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution });
            await writer.SaveChangesAsync(ct);
            entered.SetResult();
            await release.Task;
        }, isolationLevel: IsolationLevel.Serializable);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await using var reader = fixture.CreateContext();
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var snapshot = Assert.Single(await GovernedOperationSummaryQuery.ForTasksAsync(
                reader, [rootId], includeTrackedChanges: false, budget.Token));
            Assert.Equal(3000, snapshot.Summary.ChildSummary.Total);
            Assert.Equal(1, snapshot.Summary.ChildSummary.Active);
            Assert.Equal(2999, snapshot.Summary.ChildSummary.Completed);
            Assert.False(holding.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
            await holding;
        }
    }
}
