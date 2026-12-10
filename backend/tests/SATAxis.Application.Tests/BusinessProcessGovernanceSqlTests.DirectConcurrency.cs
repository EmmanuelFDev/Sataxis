using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeConcurrentVotesApplyTheCompleteProposalOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var data = await SeedAsync(setup);
        var proposal = await Service(setup, data).SaveLocalAsync(data.Type.PublicId, Request(data, "mixed"), Guid.NewGuid(), default);
        var receipt = Assert.IsType<BusinessProcessResponse>(proposal.Value).GovernedTask!;
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, receipt.ApplicationStatus);
        var workflows = await setup.ApprovalWorkflows.Where(x => x.SourceId == receipt.Id).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, workflows.Length);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var hold = new HoldApprovalDecision();
        await using var firstDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(hold).Options);
        await using var secondDb = fixture.CreateContext();
        await Task.WhenAll(firstDb.Database.OpenConnectionAsync(deadline.Token), secondDb.Database.OpenConnectionAsync(deadline.Token));
        var first = VoteAsync(firstDb, workflows[0].PublicId);
        await hold.Entered.Task.WaitAsync(deadline.Token);
        var second = VoteAsync(secondDb, workflows[1].PublicId);
        hold.Release.SetResult();
        Assert.All(await Task.WhenAll(first, second), vote => Assert.Equal(UseCaseHttpStatus.Ok, vote.Status));

        await using var verify = fixture.CreateContext();
        var request = await verify.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync(x => x.PublicId == receipt.Id);
        Assert.Equal(ModelChangeRequestStatuses.Applied, request.Status);
        Assert.Null(request.ExecutionQueueItemId);
        Assert.NotNull(request.Snapshot.EffectiveJson);
        Assert.Equal(2, await verify.ApprovalWorkflowDecisions.CountAsync());
        Assert.Equal(2, await verify.ApprovalWorkflows.CountAsync(x => x.SourceId == receipt.Id && x.Status == "Approved"));
        Assert.Equal("Applied", (await verify.ModelChangeAttempts.SingleAsync(x => x.ModelChangeRequestId == request.Id)).Result);
        Assert.Single(await verify.AuditLogs.Where(x => x.Action == "ApplyModelChange" && x.TargetEntityPublicId == receipt.Id).ToArrayAsync());
        Assert.Single(await verify.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(receipt.Id)).ToArrayAsync());
        var process = await verify.BusinessProcesses.SingleAsync(x => x.Id == data.Type.Id);
        Assert.Equal("Nuevo", process.Name);
        Assert.Equal("Inactive", process.Status);
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));

        Task<UseCaseResponse> VoteAsync(SataxisDbContext db, Guid flowId) => new AccessChangeTaskApplicationService(
            db, new Actor(data.Approver), audit: PartialUpdateSqlFixture.Audit(db))
            .ApproveAsync(receipt.Id, new("Revisado", flowId), deadline.Token);
    }

    [LiveSqlServerTheory, InlineData(true), InlineData(false), Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeRetryAndWithdrawalReachOneTerminalState(bool retryFirst)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext();
        var data = await SeedAsync(seed, approvals: false);
        const string reason = "Validar la aplicación y el retiro concurrentes";
        var process = data.Type;
        await using (var failDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new RejectConcurrentProcessUpdate(process.Code)).Options))
        {
            var updated = await Service(failDb, data).SaveLocalAsync(process.PublicId, Request(data, "name"),
                Guid.NewGuid(), default);
            Assert.Equal(ModelChangeRequestStatuses.Failed, Assert.IsType<BusinessProcessResponse>(updated.Value).GovernedTask!.ApplicationStatus);
        }
        var failed = await seed.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.Status == ModelChangeRequestStatuses.Failed);
        var retry = new RetryModelApplicationRequest(Convert.ToBase64String(failed.RowVersion), reason);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var hold = new HoldConcurrentProcessWrite(failed.PublicId, process.Code, retryFirst);
        var blockedOptions = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(hold).Options;
        await using var firstDb = new SataxisDbContext(blockedOptions);
        await using var secondDb = fixture.CreateContext();
        await Task.WhenAll(firstDb.Database.OpenConnectionAsync(deadline.Token), secondDb.Database.OpenConnectionAsync(deadline.Token));

        var first = RunAsync(firstDb, retryFirst);
        await hold.Entered.Task.WaitAsync(deadline.Token);
        var second = RunAsync(secondDb, !retryFirst);
        hold.Release.SetResult();
        var results = await Task.WhenAll(first, second);
        Assert.Equal(UseCaseHttpStatus.Ok, results[0]);
        Assert.Equal(UseCaseHttpStatus.Conflict, results[1]);

        await using var verify = fixture.CreateContext();
        var final = await verify.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync(x => x.Id == failed.Id);
        Assert.Equal(retryFirst ? ModelChangeRequestStatuses.Applied : ModelChangeRequestStatuses.Withdrawn, final.Status);
        Assert.Equal(retryFirst, final.Snapshot.EffectiveJson is not null);
        Assert.Null(final.Snapshot.ApplicationCheckpointJson);
        Assert.Equal(retryFirst ? "Nuevo" : "Original", (await verify.BusinessProcesses.SingleAsync(x => x.Id == process.Id)).Name);
        var attempts = await verify.ModelChangeAttempts.Where(x => x.ModelChangeRequestId == final.Id).OrderBy(x => x.Number)
            .Select(x => x.Result).ToArrayAsync();
        Assert.Equal(retryFirst ? new[] { "Failed", "Applied" } : new[] { "Failed" }, attempts);
        Assert.Equal(retryFirst ? 1 : 0, await verify.NotificationOccurrences.CountAsync(x => x.EventKey == CatalogModelNotice.Key(failed.PublicId)));
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));

        async Task<UseCaseHttpStatus> RunAsync(SataxisDbContext db, bool apply)
        {
            var service = new AccessChangeTaskApplicationService(db, new Actor(data.Requester), audit: PartialUpdateSqlFixture.Audit(db));
            try
            {
                var result = apply ? await service.RetryApplicationAsync(failed.PublicId, retry, deadline.Token)
                    : await service.RevertAsync(failed.PublicId, reason, deadline.Token);
                return result.Status;
            }
            catch (ResourceVersionConflictException)
            {
                return UseCaseHttpStatus.Conflict;
            }
        }
    }

    private sealed class RejectConcurrentProcessUpdate(string code) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (WritesProposedName(eventData.Context, code))
                throw new InvalidOperationException("Fallo simulado al aplicar la edición.");
            return ValueTask.FromResult(result);
        }
    }

    private sealed class HoldApprovalDecision : SaveChangesInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var hasVote = eventData.Context?.ChangeTracker.Entries<ApprovalWorkflowDecision>()
                .Any(x => x.State == EntityState.Added) == true;
            if (hasVote && Entered.TrySetResult()) await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    private sealed class HoldConcurrentProcessWrite(Guid proposal, string code, bool applying) : SaveChangesInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var matches = applying ? WritesProposedName(eventData.Context, code)
                : eventData.Context?.ChangeTracker.Entries<ModelChangeRequest>().Any(x => x.State == EntityState.Modified
                    && x.Entity.PublicId == proposal && x.Entity.Status == ModelChangeRequestStatuses.Withdrawn) == true;
            if (matches && Entered.TrySetResult()) await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    private static bool WritesProposedName(DbContext? db, string code) => db?.ChangeTracker.Entries<BusinessProcess>()
        .Any(x => x.State == EntityState.Modified && x.Entity.Code == code && x.Entity.Name == "Nuevo") == true;
}
