using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AnotherAccountOfTheSamePersonNeitherGrantsNorPreservesThisAccess(bool role, bool grant)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        using var target = new SapTarget();
        if (grant) target.RemoveTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, role);
        await using var setup = fixture.CreateContext();
        var task = await setup.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var original = await setup.Accounts.SingleAsync(x => x.Id == seed.AccountId);
        Assert.NotNull(original.PersonId);
        var other = new Account { PersonId = original.PersonId, TechnicalPlatformId = original.TechnicalPlatformId,
            Username = "OTRA195" };
        setup.Add(other);
        await setup.SaveChangesAsync();
        var state = new TechnicalAccessAssignmentStateService(setup);
        var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "otra-cuenta", "Autorización independiente");
        if (role) await state.SynchronizeRoleJustificationsAsync(other.Id, null, seed.AccessId, [source], "Otra Cuenta");
        else await state.SynchronizePermissionJustificationsAsync(other.Id, null, seed.AccessId, [source], "Otra Cuenta");
        if (grant)
        {
            task.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
            task.RecommendedAction = "Grant";
            task.AssignmentSourcesSnapshotJson = System.Text.Json.JsonSerializer.Serialize(new[] { source });
            if (!role) setup.Add(new TechnicalPermissionOperation
                { TechnicalPermissionId = seed.AccessId, OperationType = "Grant", ExecutionMode = "InheritConnector" });
        }
        await setup.SaveChangesAsync();
        await using var worker = fixture.CreateContext();
        var result = await SapService(worker).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.Equal(grant ? AccessRemediationStatuses.Cancelled : AccessRemediationStatuses.Verified, result!.Status);
        Assert.Equal(grant ? 0 : 1, target.Attempts);
        Assert.DoesNotContain(target.Roles, x => x.RoleName == "Z_OBJETIVO");
        Assert.Contains(target.Roles, x => x.RoleName == "Z_AJENO");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PermissionJustifiedBeforeLastVoteKeepsTheAccessAndTheVote() =>
        await PreserveNewSourceAsync(role: false, beforeVote: true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleJustifiedAfterLastVoteKeepsTheAccessAndTheVote() =>
        await PreserveNewSourceAsync(role: true, beforeVote: false);

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public Task NewSourceProtectsPermissionAfterVoteAndRoleBeforeVote(bool role, bool beforeVote)
        => PreserveNewSourceAsync(role, beforeVote);

    private static async Task PreserveNewSourceAsync(bool role, bool beforeVote)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var proposal = fixture.CreateContext();
        var task = await PrepareRequestedTaskAsync(proposal, seed);
        var levels = await SeedApprovalLevelsAsync(proposal, 1);
        proposal.Add(new AccessGovernancePolicy
        {
            Code = "P195", Name = "Aprobar la revocación", Status = "Active",
            TechnicalRoleId = role ? seed.AccessId : null, TechnicalPermissionId = role ? null : seed.AccessId,
            ApprovalLevels = [new() { Approvers = [new() { UserId = levels[0].UserId }], DecisionMode = ApprovalDecisionModes.Any }],
            RequiredApprovalCount = 1
        });
        await proposal.SaveChangesAsync();
        await RecalculationService(proposal).RecalculateAsync(task.PublicId, "Reevaluar el destino antes del voto.");
        Assert.Equal(AccessRemediationStatuses.PendingApproval, task.Status);
        Assert.False(await proposal.ExecutionQueueItems.AnyAsync());
        var frozen = task.EffectiveOperationHash;
        var workflow = await proposal.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        var obligation = Assert.Single(workflow.Resolution!.Obligations);
        if (beforeVote) await AddSourceAsync();
        await using (var vote = fixture.CreateContext())
        {
            var actor = new RequesterActor(await vote.SysUsers.SingleAsync(x => x.PublicId == levels[0].UserId));
            await RecalculationService(vote, actor).ApproveAsync(task.PublicId, "Autorizar esta revocación", default,
                workflow.PublicId, 1, obligation.Id, workflow.ReportCycleId, Convert.ToBase64String(workflow.RowVersion));
        }
        if (!beforeVote) await AddSourceAsync();
        await using var worker = fixture.CreateContext();
        var queue = new ExecutionQueueService(worker);
        var item = await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(5));
        Assert.NotNull(item);
        var row = await worker.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == item.Id);
        Assert.Equal(task.Id, row.EntityId);
        var service = new AccessImpactService(worker, PartialUpdateSqlFixture.Audit(worker),
            new EffectiveAccessCalculationService(worker), null!);
        var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
            Request(seed with { QueueId = row.Id, QueuePublicId = row.PublicId }));
        Assert.NotNull(result);
        Assert.Equal(AccessRemediationStatuses.Cancelled, result.Status);
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        Assert.Equal(frozen, saved.EffectiveOperationHash);
        Assert.Equal(AccessRemediationStatuses.Cancelled, saved.Status);
        Assert.Equal(1, await verify.ApprovalWorkflowDecisions.CountAsync(x => x.ApprovalWorkflowId == workflow.Id && x.Decision == "Approved"));
        Assert.Equal(1, await verify.AccessRemediationApprovals.CountAsync(x => x.AccessRemediationTaskId == task.Id));
        Assert.False(await verify.Set<PlatformAccessChangeEvidence>().AnyAsync(x => x.AccessRemediationTaskId == task.Id && x.Operation == "Revoke"));
        Assert.Equal(TechnicalAccessAssignmentStates.Present, await ObservedAsync(verify, seed));
        await using var external = new SqlConnection(verify.Database.GetConnectionString());
        await external.OpenAsync();
        await using var query = new SqlCommand("SELECT IS_ROLEMEMBER(N'rol_retorno', N'cuenta_retorno')", external);
        Assert.Equal(1, (int)(await query.ExecuteScalarAsync())!);

        async Task AddSourceAsync()
        {
            await using var other = fixture.CreateContext();
            var state = new TechnicalAccessAssignmentStateService(other);
            var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "otra-fuente", "Segunda autorización vigente");
            if (role) await state.SynchronizeRoleJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId,
                seed.AccessId, [source], "Otra fuente");
            else await state.SynchronizePermissionJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId,
                seed.AccessId, [source], "Otra fuente");
            await other.SaveChangesAsync();
        }
    }
}
