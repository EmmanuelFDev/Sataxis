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
    public async Task DirectModelChangeRecoversTheCommittedVoteAfterApplicationIsInterrupted()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db);
        var submitted = await Service(db, data).CreateLocalAsync(new(null, "CORTE-VOTO", "Alta interrumpida", "", "Active",
            "Verificar recuperación de la aprobación"), Guid.NewGuid(), default);
        var proposal = Assert.IsType<BusinessProcessResponse>(submitted.Value).GovernedTask!;
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, proposal.ApplicationStatus);
        var workflow = await db.ApprovalWorkflows.AsNoTracking().SingleAsync(x => x.SourceId == proposal.Id);

        var interruption = new InterruptEffectiveProcess("CORTE-VOTO");
        var disconnectedOptions = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(interruption).Options;
        await using (var disconnected = new SataxisDbContext(disconnectedOptions))
        {
            var vote = new AccessChangeTaskApplicationService(disconnected, new Actor(data.Approver),
                audit: PartialUpdateSqlFixture.Audit(disconnected));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => vote.ApproveAsync(proposal.Id, new("Voto persistido", workflow.PublicId)));
        }
        Assert.True(interruption.Observed);

        await using var resumed = fixture.CreateContext();
        var awaitingApplication = await resumed.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot).SingleAsync();
        Assert.Equal(proposal.Id, awaitingApplication.PublicId);
        Assert.Equal(ModelChangeRequestStatuses.Accepted, awaitingApplication.Status);
        Assert.Equal(ModelChangeApprovalStatuses.Approved, awaitingApplication.ApprovalStatus);
        Assert.Null(awaitingApplication.Snapshot.EffectiveJson);
        Assert.Single(await resumed.ApprovalWorkflowDecisions.ToArrayAsync());
        Assert.Empty(await resumed.ModelChangeAttempts.ToArrayAsync());
        Assert.False(await resumed.NotificationOccurrences.AnyAsync(x => x.EventKey == CatalogModelNotice.Key(proposal.Id)));
        var reserved = await resumed.BusinessProcesses.AsNoTracking().SingleAsync(x => x.Code == "CORTE-VOTO");
        Assert.True(reserved.CreationPending);
        Assert.Equal("Inactive", reserved.Status);

        var recovery = new AccessChangeTaskApplicationService(resumed, new Actor(data.Requester), audit: PartialUpdateSqlFixture.Audit(resumed));
        var detail = await recovery.GetByIdAsync(proposal.Id);
        Assert.True(detail!.DecisionCapability!.CanRetryDispatch);
        Assert.False(detail.DecisionCapability.CanApprove);
        var retried = await recovery.RetryApplicationAsync(proposal.Id, new(detail.ApplicationRowVersion!, "Recuperación tras el corte"), default);
        Assert.Equal(UseCaseHttpStatus.Ok, retried.Status);
        Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(retried.Value).ApplicationStatus);
        await using var verify = fixture.CreateContext();
        Assert.Equal("Active", (await verify.BusinessProcesses.SingleAsync(x => x.Id == reserved.Id)).Status);
        Assert.Single(await verify.ApprovalWorkflowDecisions.ToArrayAsync());
        Assert.Single(await verify.ModelChangeAttempts.Where(x => x.Result == "Applied").ToArrayAsync());
        Assert.Single(await verify.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(proposal.Id)).ToArrayAsync());
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }

    private sealed class InterruptEffectiveProcess(string code) : SaveChangesInterceptor
    {
        public bool Observed { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<BusinessProcess>().Any(x => x.State == EntityState.Modified
                && x.Entity.Code == code && !x.Entity.CreationPending && x.Entity.Status == "Active") == true)
            {
                Observed = true;
                throw new OperationCanceledException("Interrupción simulada al comenzar a aplicar el alta.");
            }
            return ValueTask.FromResult(result);
        }
    }
}
