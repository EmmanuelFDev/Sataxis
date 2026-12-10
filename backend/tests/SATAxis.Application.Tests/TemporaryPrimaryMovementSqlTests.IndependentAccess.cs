using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, "Vigente")]
    [InlineData(true, "Vigente")]
    [InlineData(true, "Retornada")]
    [InlineData(true, "Cancelada")]
    public async Task LogicalAccountBlockKeepsSharedPackagesTogetherAndLetsIndependentAccessAdvance(bool packaged, string dispatchState)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, ambiguous: true, directTarget: !packaged);
        await using var db = fixture.CreateContext();
        var personId = scenario.Person.Id;
        var targetPosition = await db.OrganizationUnitPositions.Where(pair => pair.Id == scenario.Target.OrganizationUnitPositionId)
            .Select(pair => pair.PositionId).SingleAsync();
        var laborRole = await db.PositionLaborRoles.Where(link => link.PositionId == targetPosition)
            .Select(link => link.LaborRoleId).SingleAsync();
        // El tercer destino queda justificado sólo por la nueva posición y ya tiene receptor.
        db.Remove(await db.PersonAdditionalLaborRoleAssignments.SingleAsync());
        var roleId = await db.TechnicalRoles.Select(role => role.Id).SingleAsync();
        if (packaged)
            db.Add(new TechnicalRolePermission { TechnicalRoleId = roleId, TechnicalPermissionId = scenario.UnrelatedPermission.Id });
        else
            db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole,
                TechnicalPermissionId = scenario.UnrelatedPermission.Id });
        if (!packaged)
            db.Add(new ApplicationConnectorAccountRecipient { PersonId = personId,
                BusinessApplicationConnectorId = scenario.UnrelatedRelation.Id, AccountTechnicalConnectionId = scenario.Identity.Id });
        var source = new ExecutionQueueItem
        {
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = scenario.Target.Id,
            RequestSource = FormalLogicalAccountCause.FormalLifecycleSource,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Move,
            Status = ExecutionQueueStatuses.Completed, PayloadJson = """{"reason":"Traslado con acceso independiente"}"""
        };
        db.Add(source);
        await db.SaveChangesAsync();
        await new OrganizationalAssignmentReconciliationCheckpointService(db).CaptureAsync(source, personId,
            scenario.Target.Id, scenario.Source.Id, default);
        var frozenJson = source.ResultJson;
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(frozenJson)!;
        var scope = checkpoint.PersonScopes[personId];
        Assert.Equal(!packaged, checkpoint.IndependentFormalPermissionIds is not null);
        Assert.DoesNotContain(nameof(checkpoint.IndependentFormalPermissionIds), ExecutionQueuePublicSerialization.SanitizeJson(frozenJson));
        Assert.Contains(scenario.SourcePermission.Id, scope.RemovedTechnicalPermissionIds!);
        Assert.Contains(scenario.TargetPermission.Id, scope.GrantTechnicalPermissionIds!);
        Assert.Contains(scenario.UnrelatedPermission.Id, scope.GrantTechnicalPermissionIds!);
        var evaluation = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = personId, ParentExecutionQueueItemId = source.Id,
            Status = ExecutionQueueStatuses.Running
        };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var service = RecipientService(db);
        var result = await service.ReconcilePolicyAccountsByInternalIdAsync(personId, "Traslado con acceso independiente",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
        Assert.Equal(frozenJson, source.ResultJson);
        Assert.Equal(packaged ? 2 : 1, result.Deviations.Count);
        Assert.Equal("PendingAccountResolution", result.Outcome);

        var registrations = await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement).ToArrayAsync();
        var cause = Assert.Single(registrations.Select(FormalLogicalAccountCause.Read)
            .Where(item => item.RelationshipId == scenario.TargetRelation.Id));
        Assert.Equal(!packaged, cause.Partitioned);
        Assert.Equal(packaged, cause.RequiresPackage);
        Assert.Equal(new[] { scenario.TargetPermission.Id }, cause.PermissionIds);
        var tasks = await db.AccessRemediationTasks.OrderBy(task => task.Id).ToArrayAsync();
        Assert.Equal(packaged ? 0 : 2, tasks.Length);
        if (!packaged)
        {
            Assert.Contains(tasks, task => task.TechnicalPermissionId == scenario.SourcePermission.Id
                && task.RemediationType == "GovernedPermissionRevoke");
            Assert.Contains(tasks, task => task.TechnicalPermissionId == scenario.UnrelatedPermission.Id
                && task.RemediationType == "GovernedPermissionGrant");
        }
        foreach (var task in tasks)
        {
            var operation = task.RemediationType.EndsWith("Revoke", StringComparison.Ordinal) ? "Revoke" : "Grant";
            var execution = new PolicyAccessReconciliationExecutionScopeService(db);
            Assert.Null(await execution.ValidateAsync(task, personId, operation, default));
            var unit = Assert.Single(await execution.ReadAuthorizedTaskScopesAsync(task, personId, operation, default));
            Assert.Equal(task.TechnicalPermissionId!.Value, Assert.Single(unit.TechnicalPermissionIds));
            Assert.Empty(await new TechnicalRolePackagePreflightService(db).ValidateTaskAsync(task, true, default));
        }

        var retry = await service.ReconcilePolicyAccountsByInternalIdAsync(personId, "Reevaluación",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
        Assert.Equal("PendingAccountResolution", retry.Outcome);
        Assert.Equal(0, retry.GeneratedTasks);
        Assert.Equal(packaged ? 0 : 2, await db.AccessRemediationTasks.CountAsync());
        Assert.Equal(packaged ? 2 : 1, await db.ExecutionQueueItems.CountAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement));

        evaluation.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var candidate = await AddRecipientCandidateAsync(db, personId, scenario.Account.TechnicalPlatformId,
            scenario.Identity.ConnectorId, scenario.Identity.TechnicalConnectionId, "receptor_del_traslado");
        Assert.DoesNotContain(candidate.AccountId, scope.AccountIds!);
        var account = await db.Accounts.SingleAsync(row => row.Id == candidate.AccountId);
        var incident = await db.AccessDeviations.SingleAsync(item => item.BusinessApplicationConnectorId == scenario.TargetRelation.Id);
        var operatorUser = new SysUser
        {
            Username = "operador.traslado", Email = "operador@example.invalid", IsActive = true
        };
        db.Add(operatorUser);
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "RECEPTOR-TRASLADO", Name = "Aplicar selección de receptor", EntityType = nameof(Account),
            OperationType = ExecutionOperationTypes.UpdateConnectors, ExecutionMode = ActionExecutionModes.Immediate,
            RequiredApprovalCount = 0, Status = "Active"
        });
        await db.SaveChangesAsync();
        var requester = new LogicalContinuationActor(operatorUser);
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, requester), requester: requester);
        var response = await model.ResolveRecipientAccountDeviationAsync(incident.PublicId,
            new ResolveRecipientAccountDeviationRequest(account.PublicId, "Seleccionar la Cuenta del traslado") { RowVersion = incident.RowVersion });
        Assert.True(response.Status == UseCaseHttpStatus.Ok, System.Text.Json.JsonSerializer.Serialize(response.Value));
        if (packaged)
        {
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.RequestSource == LogicalAccountPackageContinuation.Source));
            var second = await db.AccessDeviations.SingleAsync(item => item.BusinessApplicationConnectorId == scenario.UnrelatedRelation.Id);
            var otherIdentity = await AddRecipientCandidateAsync(db, personId, scenario.Account.TechnicalPlatformId,
                scenario.Identity.ConnectorId, scenario.Identity.TechnicalConnectionId, "receptor_del_segundo_destino");
            var other = await db.Accounts.SingleAsync(row => row.Id == otherIdentity.AccountId);
            var selected = await model.ResolveRecipientAccountDeviationAsync(second.PublicId,
                new ResolveRecipientAccountDeviationRequest(other.PublicId, "Completar el segundo destino del paquete") { RowVersion = second.RowVersion });
            Assert.True(selected.Status == UseCaseHttpStatus.Ok, System.Text.Json.JsonSerializer.Serialize(selected.Value));
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            var bundle = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == LogicalAccountPackageContinuation.Source);
            Assert.Equal(source.Id, bundle.ParentExecutionQueueItemId);
            if (dispatchState == "Retornada")
            {
                var returnedAt = DateTimeOffset.UtcNow.AddSeconds(-1);
                var target = await db.PersonOrganizationalAssignments.SingleAsync(item => item.Id == scenario.Target.Id);
                target.ValidTo = returnedAt;
                db.Add(new PersonOrganizationalAssignment { PersonId = personId,
                    OrganizationUnitPositionId = scenario.Source.OrganizationUnitPositionId,
                    IsPrimary = true, ValidFrom = returnedAt, AssignmentSource = "Manual" });
                await db.SaveChangesAsync();
            }
            else if (dispatchState == "Cancelada")
            {
                source.Status = ExecutionQueueStatuses.Cancelled;
                await db.SaveChangesAsync();
            }
            var personBefore = await db.Persons.AsNoTracking().SingleAsync(item => item.Id == personId);
            var reevaluated = await DispatchPackageContinuationAsync(db, model, bundle);
            var personAfter = await db.Persons.AsNoTracking().SingleAsync(item => item.Id == personId);
            Assert.Equal(personBefore.EmploymentStatus, personAfter.EmploymentStatus);
            Assert.Equal(personBefore.RowVersion, personAfter.RowVersion);
            if (dispatchState != "Vigente")
            {
                Assert.Equal("NoAffectedTargets", reevaluated.Outcome);
                Assert.Empty(await db.AccessRemediationTasks.AsNoTracking().ToArrayAsync());
                Assert.Equal(frozenJson, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.Id == source.Id)).ResultJson);
                return;
            }
            Assert.True(reevaluated.Outcome == "TasksScheduled", reevaluated.Message);
            var generated = await db.AccessRemediationTasks.AsNoTracking().ToArrayAsync();
            Assert.Equal(3, generated.Length);
            Assert.Contains(generated, task => task.AccountId == account.Id && task.TechnicalPermissionId == scenario.TargetPermission.Id);
            Assert.Contains(generated, task => task.AccountId == other.Id && task.TechnicalPermissionId == scenario.UnrelatedPermission.Id);
            var allowedWhole = (await new PolicyAccessReconciliationExecutionScopeService(db).ReadOriginScopeAsync(bundle.Id, personId, default))!;
            Assert.False(allowedWhole.AllowsPhysicalOperation(account.Id, null, scenario.UnrelatedPermission.Id, "Grant"));
            Assert.Contains(generated, task => task.TechnicalPermissionId == scenario.SourcePermission.Id
                && task.RemediationType == "GovernedPermissionRevoke");
            Assert.Equal(frozenJson, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.Id == source.Id)).ResultJson);
            return;
        }
        var continuation = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == FormalLogicalAccountCause.ContinuationSource);
        var resumed = PolicyAccessReconciliationCheckpoint.Read(continuation.ResultJson)!.PersonScopes[personId];
        Assert.Equal(scenario.TargetPermission.Id, Assert.Single(resumed.GrantTechnicalPermissionIds!));
        Assert.Empty(resumed.RemovedTechnicalPermissionIds ?? []);
        Assert.Equal(3, await db.AccessRemediationTasks.CountAsync());

        db.Add(new TechnicalRolePermission { TechnicalRoleId = roleId, TechnicalPermissionId = scenario.TargetPermission.Id });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new TechnicalRolePackagePreflightService(db).ValidateTaskAsync(tasks[0], true, default));
    }
}
