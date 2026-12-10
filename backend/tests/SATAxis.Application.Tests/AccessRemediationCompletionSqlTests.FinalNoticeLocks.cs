using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Infrastructure.Data;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingAccessReservesTheFinalNoticeOnlyWhenItsCycleAlsoChanges(bool redefine)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgileStructureModelApplication,
            EntityType = "AgileGuild", OperationType = "Deactivate", Status = ExecutionQueueStatuses.Completed,
            FinishedAt = DateTimeOffset.UtcNow };
        await using (var setup = fixture.CreateContext())
        {
            setup.Add(root);
            await setup.SaveChangesAsync();
            (await setup.ExecutionQueueItems.SingleAsync(row => row.Id == seed.QueueId)).ParentExecutionQueueItemId = root.Id;
            (await setup.AccessRemediationTasks.SingleAsync(row => row.Id == seed.TaskId)).Status = AccessRemediationStatuses.PendingExecution;
            await setup.SaveChangesAsync();
        }
        await using var closer = fixture.CreateContext();
        await closer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await closer.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            // Reproducir el orden del cierre: primero las tareas y luego el aviso.
            _ = await closer.AccessRemediationTasks.AsNoTracking().Where(row => row.TechnicalPermissionId == seed.AccessId)
                .Select(row => row.Status).ToArrayAsync();
            var beforeUpdate = new BeforeTaskUpdate(async ct =>
            {
                var resource = $"SATAxis.OperationFinalNotice:{root.PublicId:D}";
                Assert.Equal(redefine ? 0 : 1, await closer.Database.SqlQuery<int>(
                    $"SELECT APPLOCK_TEST('public', {resource}, 'Exclusive', 'Transaction') AS [Value]").SingleAsync(ct));
                if (!redefine) await OperationFinalNotice.LockAsync(closer, root.PublicId, ct);
                await transaction.CommitAsync(ct);
            });
            await using var worker = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
                .AddInterceptors(beforeUpdate).Options);
            var task = await worker.AccessRemediationTasks.SingleAsync(row => row.Id == seed.TaskId);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            task.Status = AccessRemediationStatuses.Running;
            if (redefine) task.EffectiveOperationHash = new string('A', 64);
            await worker.SaveChangesAsync(deadline.Token);
            Assert.True(beforeUpdate.Reached);
            await using var check = fixture.CreateContext();
            Assert.Equal(AccessRemediationStatuses.Running, await check.AccessRemediationTasks.AsNoTracking()
                .Where(row => row.Id == seed.TaskId).Select(row => row.Status).SingleAsync());
        });
    }

    [Fact]
    public async Task TwoWorkersFinishingChildrenInOppositeRootOrderPublishOneFinalPerRoot()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var roots = Enumerable.Range(1, 2).Select(id => new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AgileStructureModelApplication, EntityType = "AgileGuild",
            EntityId = id, Status = ExecutionQueueStatuses.Running, OperationType = "Deactivate"
        }).ToArray();
        setup.AddRange(roots);
        await setup.SaveChangesAsync();
        var children = roots.SelectMany(root => Enumerable.Range(0, 2).Select(_ => new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = "Person",
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Running
        })).ToArray();
        setup.AddRange(children);
        await setup.SaveChangesAsync();
        foreach (var root in roots)
        {
            root.Status = ExecutionQueueStatuses.Completed;
            root.FinishedAt = DateTimeOffset.UtcNow;
        }
        await setup.SaveChangesAsync();
        var rootIds = roots.Select(root => root.PublicId).ToArray();
        Assert.False(await setup.NotificationOccurrences.AnyAsync(notice => rootIds.Contains(notice.SourceId) && notice.Kind == "ProcessResult"));

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readers = 0;
        async Task Finish(long first, long second)
        {
            await using var db = fixture.CreateContext();
            foreach (var id in new[] { first, second })
            {
                var child = await db.ExecutionQueueItems.SingleAsync(row => row.Id == id);
                child.Status = ExecutionQueueStatuses.Failed;
                child.FinishedAt = DateTimeOffset.UtcNow;
            }
            if (Interlocked.Increment(ref readers) == 2) ready.SetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await db.SaveChangesAsync();
        }
        await Task.WhenAll(Finish(children[0].Id, children[2].Id), Finish(children[3].Id, children[1].Id));
        await using var check = fixture.CreateContext();
        foreach (var root in roots)
        {
            var result = Assert.Single(await check.NotificationOccurrences.Where(notice => notice.SourceId == root.PublicId
                && notice.Kind == "ProcessResult").ToArrayAsync());
            Assert.Equal("Error", result.Severity);
        }
    }

    private sealed class BeforeTaskUpdate(Func<CancellationToken, Task> inspect) : DbCommandInterceptor
    {
        internal bool Reached { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!Reached && command.CommandText.Contains("UPDATE [sataxis].[AccessRemediationTask]", StringComparison.Ordinal))
            {
                Reached = true;
                await inspect(cancellationToken);
            }
            return result;
        }
    }

    [Fact]
    public async Task VerifiedAccessAcquiresSharedRegistrationBeforeWritingAndKeepsTheAccountUntilCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var worker = fixture.CreateContext();
        var original = await worker.AccessRemediationTasks.SingleAsync(row => row.Id == seed.TaskId);
        var projection = $"SATAxis:AccountAccess:{seed.AccountId}";
        var completion = new AccessImpactService.AccessRemediationCompletion(
            AccessImpactService.CompletionAuthority(original), seed.AccountId, async (task, ct) =>
            {
                var registration = await worker.Database.SqlQuery<string>(
                    $"SELECT APPLOCK_MODE('public', 'SATAxis.ExecutionQueue.ModelRegistration', 'Transaction') AS [Value]").SingleAsync(ct);
                Assert.Equal("Shared", registration);
                await using var other = fixture.CreateContext();
                await other.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    await using var transaction = await other.Database.BeginTransactionAsync(ct);
                    Assert.Equal(1, await other.Database.SqlQuery<int>(
                        $"SELECT APPLOCK_TEST('public', 'SATAxis.ExecutionQueue.ModelRegistration', 'Shared', 'Transaction') AS [Value]").SingleAsync(ct));
                    Assert.Equal(0, await other.Database.SqlQuery<int>(
                        $"SELECT APPLOCK_TEST('public', 'SATAxis.ExecutionQueue.ModelRegistration', 'Exclusive', 'Transaction') AS [Value]").SingleAsync(ct));
                    Assert.Equal(0, await other.Database.SqlQuery<int>(
                        $"SELECT APPLOCK_TEST('public', {projection}, 'Exclusive', 'Transaction') AS [Value]").SingleAsync(ct));
                    await transaction.RollbackAsync(ct);
                });
                await ApplyVerifiedAsync(worker, task, seed, DateTimeOffset.UtcNow, ct);
            });
        await Service(worker).PersistAccessRemediationCompletionAsync(seed.TaskId, completion, Request(seed), Owner(seed), CreateRun);
        await using var verify = fixture.CreateContext();
        Assert.Equal(AccessRemediationStatuses.Verified, (await verify.AccessRemediationTasks.SingleAsync(row => row.Id == seed.TaskId)).Status);
        Assert.Equal(1, await verify.AutomatedRemediationRuns.CountAsync(row => row.AccessRemediationTaskId == seed.TaskId));
    }
}
