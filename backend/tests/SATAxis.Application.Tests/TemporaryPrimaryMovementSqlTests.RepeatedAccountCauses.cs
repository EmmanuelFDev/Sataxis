using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NewReuseDecisionResolvesTheReceiverDespiteAnEarlierDeferredCause()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, directTarget: true);
        await using var db = fixture.CreateContext();
        var original = await db.ExecutionQueueItems.SingleAsync(item => item.Id == seed.OriginId);
        original.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        original.RequestSource = FormalLogicalAccountCause.FormalLifecycleSource;
        original.EntityId = seed.Target.Id;
        var scope = new PolicyAccessReconciliationScope([], [], [seed.TargetPermission.Id],
            AccountIds: [seed.Account.Id], ReconcileAccountSelection: true,
            GrantTechnicalPermissionIds: [seed.TargetPermission.Id]);
        original.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(PersonOrganizationalAssignment), seed.Target.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [seed.Person.Id] = scope }).Write("{}");
        db.AddRange(new SystemParameter { Key = LogicalAccountRecipientPolicy.ExistingLinkKey, Value = LogicalAccountRecipientPolicy.ExplicitLink },
            new ActionGovernancePolicy { Code = "REUTILIZAR-CAUSA-192", Name = "Reutilizar Cuenta existente",
                EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateConnectors,
                ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        await TemporalAccessDestinationBinding.CaptureAsync(db, original, default);
        var firstEvaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = original.Id,
            Status = ExecutionQueueStatuses.Running };
        db.Add(firstEvaluation);
        await db.SaveChangesAsync();
        var actor = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, actor), requester: actor);
        await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Primera necesidad diferida",
            internalOriginExecutionQueueItemId: firstEvaluation.Id, reconciliationScope: scope);
        var firstRegistration = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement));

        var account = await db.Accounts.SingleAsync();
        var connectorId = await db.Connectors.Select(item => item.PublicId).SingleAsync();
        var applicationId = await db.BusinessApplications.Where(item => item.Id == seed.TargetPermission.BusinessApplicationId)
            .Select(item => item.PublicId).SingleAsync();
        var decision = new AcceptedLogicalAccountDecision(applicationId, connectorId, false, LogicalAccountDecisionMode.Reuse,
            null, account.Username, null, account.PublicId, ReusableIdentityRevision: account.IdentityRevision);
        var nextOrigin = new ExecutionQueueItem { JobType = original.JobType, RequestSource = original.RequestSource,
            EntityType = original.EntityType, EntityId = original.EntityId, Status = ExecutionQueueStatuses.Completed,
            ResultJson = original.ResultJson,
            PayloadJson = JsonSerializer.Serialize(new { logicalAccountDecisions = new[] { decision } }) };
        db.Add(nextOrigin);
        firstEvaluation.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        await TemporalAccessDestinationBinding.CaptureAsync(db, nextOrigin, default);
        var nextEvaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = nextOrigin.Id,
            Status = ExecutionQueueStatuses.Running };
        db.Add(nextEvaluation);
        await db.SaveChangesAsync();
        await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Nueva selección de Cuenta existente",
            internalOriginExecutionQueueItemId: nextEvaluation.Id, reconciliationScope: scope);

        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement));
        var resolution = Assert.Single(await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement).ToArrayAsync());
        var selectedRegistration = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId != firstRegistration.PublicId
            && item.JobType == ExecutionQueueTypes.LogicalAccountRequirement);
        Assert.Equal(nextOrigin.Id, selectedRegistration.ParentExecutionQueueItemId);
        Assert.Contains(selectedRegistration.PublicId.ToString(), resolution.PayloadJson);
        nextEvaluation.Status = ExecutionQueueStatuses.Completed;
        resolution.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var result = await model.ResolveLogicalAccountRequirementByInternalIdAsync(resolution.Id);
        Assert.Equal("AwaitingAccountApplication", result.Outcome);
        Assert.Equal(result, await model.ResolveLogicalAccountRequirementByInternalIdAsync(resolution.Id));
        var preparation = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == result.ApprovalTaskId);
        Assert.Equal(ExecutionOperationTypes.UpdateConnectors, preparation.OperationType);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == seed.TargetRelation.Id));
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        preparation.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(preparation.Id);
        await model.ApplyCreationPlanByInternalIdAsync(preparation.Id);
        Assert.Single(await db.Accounts.ToArrayAsync());
        Assert.Equal(account.Id, await db.ApplicationConnectorAccountRecipients.Where(item => item.BusinessApplicationConnectorId == seed.TargetRelation.Id)
            .Select(item => item.AccountTechnicalConnection.AccountId).SingleAsync());
        var grants = await db.AccessRemediationTasks.Where(item => item.RemediationType == "GovernedPermissionGrant").ToArrayAsync();
        Assert.Equal(seed.TargetPermission.Id, Assert.Single(grants).TechnicalPermissionId);
        Assert.Equal("AlreadyResolved", (await model.ResolveLogicalAccountRequirementByInternalIdAsync(resolution.Id)).Outcome);
    }
}
