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
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ScheduledAccountWaitsForApprovalAndGrantsOnlyAfterItsEffectiveDate(bool cancel, bool late)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: cancel);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "preparar.192", Email = "preparar192@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "autorizar.192", Email = "autorizar192@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(requester, approver, role, ImmediatePositionAssignmentPolicy(),
            new ActionGovernancePolicy { Code = "CANCEL-192", Name = "Cancelar programación formal", EntityType = nameof(Person),
                OperationType = ExecutionOperationTypes.RemoveOrganizationalAssignment, ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        (await db.Accounts.SingleAsync()).Status = "Inactive";
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "FUTURA-192", Name = "Aprobar Cuenta futura", EntityType = nameof(Account), OperationType = ExecutionOperationTypes.Create,
            ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = approver.PublicId }], Status = "Active"
        });
        await db.SaveChangesAsync();

        var actor = new LogicalContinuationActor(requester);
        var service = new PersonOrganizationalAssignmentLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, actor), currentSysUser: actor);
        var when = DateTimeOffset.UtcNow.AddSeconds(40);
        var command = (await CreateInteractiveAssignmentRequestAsync(db, seed)) with { ValidFrom = when };
        var preview = await service.PreviewAssignmentApprovalAsync(command, requester.PublicId);
        var row = Assert.Single(Assert.IsType<ApprovalPreviewDto>(preview.Value).LogicalAccountRequirements!);
        var decision = new LogicalAccountRequirementDecision(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion,
            LogicalAccountDecisionMode.Manual, ManualAccount: new("preparada_192", null, null, false, false, "Motivo de la Cuenta futura"));
        Assert.Equal(UseCaseHttpStatus.Created, (await service.CreateAsync(command with { LogicalAccountDecisions = [decision] })).Status);
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == PersonDefinitionContinuation.Source);
        var originalResult = origin.ResultJson;
        Assert.Equal(ExecutionQueueStatuses.Scheduled, origin.Status);
        var prepare = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == ScheduledLogicalAccountPreparation.Source);
        Assert.Equal(prepare.Id, (await new ExecutionQueueService(db).ClaimNextAsync("prueba-preparar", TimeSpan.FromMinutes(2)))?.Id);
        var worker = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: worker);
        var pending = await model.ResolveLogicalAccountRequirementByInternalIdAsync(prepare.Id);
        Assert.True(pending.Outcome == "AwaitingAccountApplication", pending.Message);
        Assert.Equal(pending, await model.ResolveLogicalAccountRequirementByInternalIdAsync(prepare.Id));
        Assert.Single(await db.Accounts.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());

        if (late)
        {
            await WaitUntilEffectiveAsync(when);
            var firstEvaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
            origin.Status = ExecutionQueueStatuses.Running;
            db.Add(firstEvaluation);
            await db.SaveChangesAsync();
            var frozen = PolicyAccessReconciliationCheckpoint.Read(originalResult)!.PersonScopes[seed.Person.Id];
            var delayed = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Vigencia con Cuenta pendiente",
                internalOriginExecutionQueueItemId: firstEvaluation.Id, reconciliationScope: frozen);
            Assert.True(delayed.Outcome == "PendingAccountResolution", delayed.Message);
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            origin.Status = ExecutionQueueStatuses.Completed;
            firstEvaluation.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }

        var plan = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == pending.ApprovalTaskId);
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new LogicalContinuationActor(approver))
            .ApproveAsync(plan.PublicId, new("Autorizar la Cuenta antes de la vigencia", workflow.PublicId))).Status);
        plan.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(plan.Id);
        await model.ApplyCreationPlanByInternalIdAsync(plan.Id);
        var created = await db.Accounts.SingleAsync(item => item.Username == "preparada_192");
        Assert.True(await db.ApplicationConnectorAccountRecipients.AnyAsync(item => item.BusinessApplicationConnectorId == seed.TargetRelation.Id
            && item.AccountTechnicalConnection.AccountId == created.Id));
        if (late)
        {
            var continuation = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == FormalLogicalAccountCause.ContinuationSource);
            var resumed = PolicyAccessReconciliationCheckpoint.Read(continuation.ResultJson)!.PersonScopes[seed.Person.Id];
            Assert.Equal(seed.TargetPermission.Id, Assert.Single(resumed.GrantTechnicalPermissionIds!));
            Assert.Equal(created.Id, Assert.Single(resumed.AccountIds!));
            Assert.False(await db.AccessRemediationTasks.AnyAsync(task => task.TechnicalPermissionId == seed.UnrelatedPermission.Id));
            return;
        }
        Assert.True(DateTimeOffset.UtcNow < when);
        Assert.False(await db.AccessRemediationTasks.AnyAsync(task => task.TechnicalPermissionId.HasValue || task.TechnicalRoleId.HasValue));
        Assert.Equal(originalResult, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.Id == origin.Id)).ResultJson);
        var scopes = new PolicyAccessReconciliationExecutionScopeService(db);
        Assert.Empty((await scopes.ReadOriginScopeAsync(origin.Id, seed.Person.Id, default))!.PreparedAccounts);
        if (cancel)
        {
            var assignment = await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync(item => item.Id == origin.EntityId);
            var response = await service.CancelFutureAsync(assignment.PublicId, new("Cancelar la asignación antes de su vigencia"));
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
            Assert.Empty((await scopes.ReadOriginScopeAsync(origin.Id, seed.Person.Id, default))!.PreparedAccounts);
            Assert.True(await db.Accounts.AnyAsync(item => item.Id == created.Id));
            Assert.False(await db.AccessRemediationTasks.AnyAsync(task => task.TechnicalPermissionId.HasValue || task.TechnicalRoleId.HasValue));
            return;
        }

        await WaitUntilEffectiveAsync(when);
        var authorized = (await scopes.ReadOriginScopeAsync(origin.Id, seed.Person.Id, default))!;
        var prepared = Assert.Single(authorized.PreparedAccounts);
        Assert.Equal(seed.TargetRelation.Id, prepared.RelationshipId);
        var recipientId = Assert.Single(authorized.PreparedAccounts).RecipientId;
        Assert.True(authorized.AllowsPhysicalOperation(created.Id, null, seed.TargetPermission.Id, "Grant", recipientId));
        Assert.False(authorized.AllowsPhysicalOperation(created.Id, null, seed.TargetPermission.Id, "Grant", recipientId + 1));
        Assert.False(authorized.AllowsPhysicalOperation(created.Id, null, seed.TargetPermission.Id, "Revoke", recipientId));
        Assert.False(authorized.AllowsPhysicalOperation(created.Id, null, seed.UnrelatedPermission.Id, "Grant", recipientId));
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var scope = PolicyAccessReconciliationCheckpoint.Read(originalResult)!.PersonScopes[seed.Person.Id];
        var result = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Aplicar la nueva vigencia",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
        Assert.True(result.Outcome == "TasksScheduled", JsonSerializer.Serialize(new { result.Outcome, result.Message }));
        Assert.Contains(await db.AccessRemediationTasks.ToArrayAsync(), task => task.AccountId == created.Id
            && task.ConnectorId == seed.TargetRelation.ConnectorId && task.TechnicalPermissionId == seed.TargetPermission.Id);
        Assert.DoesNotContain(await db.AccessRemediationTasks.ToArrayAsync(), task => task.TechnicalPermissionId == seed.UnrelatedPermission.Id);
    }

    private static async Task WaitUntilEffectiveAsync(DateTimeOffset effectiveAt)
    {
        var remaining = effectiveAt - DateTimeOffset.UtcNow;
        if (remaining > TimeSpan.Zero) await Task.Delay(remaining + TimeSpan.FromMilliseconds(100));
    }
}
