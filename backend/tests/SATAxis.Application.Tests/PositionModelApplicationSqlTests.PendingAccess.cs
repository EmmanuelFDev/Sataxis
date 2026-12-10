using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingPermissionRevokeDoesNotReserveTheAppliedUnitsPositionOrApproveItsRoleRemoval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var actors = await ActorsAsync(db);
        await AssignAsync(db, seed, 0);
        var person = seed.People[0];
        var permission = seed.Permissions[0];
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id, Username = "p195" };
        var policy = new AccessGovernancePolicy
        {
            Code = "PT1", Name = "Revocación de PT1", Status = "Active", RequiredApprovalCount = 1,
            ApprovalLevels = [new() { Approvers = [new() { UserId = actors.Approver.PublicId }], DecisionMode = ApprovalDecisionModes.Any }]
        };
        db.AddRange(account, policy, Policy(nameof(Position), ExecutionOperationTypes.RemoveLaborRole, actors.Approver));
        await db.SaveChangesAsync();
        var actor = new Actor(actors.Requester);
        var units = new OrganizationTreeAdministrationService(db, null!, new AccessChangeTaskApplicationService(db, actor), PartialUpdateSqlFixture.Audit(db));
        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        await units.UpdateAsync("unit", unit.PublicId, await FormalUnitRequestAsync(db, seed, status: "Inactive"));
        var root = await db.ExecutionQueueItems.SingleAsync();
        async Task RemoveRoleAsync()
        {
            var models = Models(db, actor);
            var before = (await models.GetAsync(seed.Position.PublicId))!;
            await models.SaveAsync(seed.Position.PublicId, PutPositionLaborRoleModelRequest.From(before).ToSaveRequest() with
            { LaborRoleIds = [], Reason = "Retirar RL1 de P1" });
        }
        var conflict = await Assert.ThrowsAsync<InvalidOperationException>(RemoveRoleAsync);
        Assert.Contains("La Posición ya tiene una propuesta", conflict.Message);
        db.ChangeTracker.Clear();
        await RunAsync(db, await db.ExecutionQueueItems.SingleAsync());
        await units.ApplyModelByInternalTaskIdAsync(root.Id);
        db.ChangeTracker.Clear();
        var applied = await db.AccessChangeEntitySnapshots.SingleAsync();
        Assert.NotNull(applied.AppliedAt);
        var scope = PolicyAccessReconciliationCheckpoint.Read(applied.ApplicationCheckpointJson)!.PersonScopes[person.Id];
        Assert.Contains(permission.Id, scope.RemovedTechnicalPermissionIds!);

        // Representar el corte después del cálculo del hijo, sin ejecutar un Conector.
        var parent = await db.ExecutionQueueItems.SingleAsync();
        parent.Status = ExecutionQueueStatuses.Completed;
        parent.LockedUntil = null;
        parent.LockedByWorkerName = "";
        var child = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = parent.Id, JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Completed,
            PayloadJson = JsonSerializer.Serialize(new AccessModelPersonReconciliationRequest(person.Id, "Reconcile", null,
                true, false, "", "p195", ReconciliationScope: scope))
        };
        db.Add(child);
        await db.SaveChangesAsync();
        var revoke = new AccessRemediationTask
        {
            TaskNumber = "P195-PT1", RemediationType = "GovernedPermissionRevoke", RecommendedAction = "Revoke",
            AccountId = account.Id, PersonId = person.Id, TechnicalPermissionId = permission.Id,
            Status = AccessRemediationStatuses.PendingApproval, RequiredApprovalCount = 1,
            GovernancePolicyIds = policy.PublicId.ToString(), Justification = "Revocación por baja de Unidad"
        };
        db.Add(revoke);
        await AccessRemediationTaskOriginRecorder.RecordAsync(db, revoke, child.Id, default);
        db.ChangeTracker.Clear();
        await RemoveRoleAsync();
        await using var check = fixture.CreateContext();
        var proposal = await check.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Position));
        Assert.Equal(ExecutionOperationTypes.RemoveLaborRole, proposal.OperationType);
        Assert.Equal(AccessRemediationStatuses.PendingApproval, (await check.AccessRemediationTasks.SingleAsync()).Status);
        Assert.Equal(child.Id, (await check.Set<AccessRemediationTaskOrigin>().SingleAsync()).ExecutionQueueItemId);
        Assert.Single(await check.ApprovalWorkflows.Where(x => x.SourceId == proposal.PublicId && x.IsCurrent).ToArrayAsync());
        Assert.Single(await check.ApprovalWorkflows.Where(x => x.SourceId == revoke.PublicId && x.IsCurrent).ToArrayAsync());
        Assert.Empty(await check.ApprovalWorkflowDecisions.ToArrayAsync());
        Assert.False(await check.ExecutionQueueItems.AnyAsync(x => x.JobType == ExecutionQueueTypes.AccessRemediationExecution));
        Assert.Equal(seed.Roles[0].Id, (await check.PositionLaborRoles.SingleAsync()).LaborRoleId);
    }
}
