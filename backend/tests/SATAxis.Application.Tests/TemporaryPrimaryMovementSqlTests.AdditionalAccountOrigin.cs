using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Access;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AdditionalLaborRoleUsesTheUnattendedPolicyAndContinuesOnlyItsOwnAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonAdditionalLaborRoleAssignments.SingleAsync();
        (await db.Accounts.SingleAsync()).Status = "Inactive";
        db.AddRange(
            new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey, Value = "rol.{{EmployeeNumber}}" },
            new SystemParameter { Key = LogicalAccountRecipientPolicy.ActionKey, Value = LogicalAccountRecipientPolicy.AttemptAutomatic },
            new ActionGovernancePolicy { Code = "CREAR-192", Name = "Crear Cuenta lógica", EntityType = nameof(Account),
                OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        await db.SaveChangesAsync();
        var scope = await new PolicyAccessReconciliationScopeService(db)
            .ForAdditionalLaborRoleAsync(seed.Person.Id, assignment.Id, assignment.LaborRoleId, default);
        var origin = await PersonDefinitionContinuation.EnqueueAsync(db, nameof(PersonAdditionalLaborRoleAssignment), assignment.Id,
            seed.Person.Id, assignment.ValidFrom!.Value, scope, "Aplicar Rol Laboral adicional", null, default);
        var (model, job) = await PrepareInteractiveAccountJobAsync(db, seed.Person.Id);
        var registration = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement);
        Assert.Equal(origin.Id, registration.ParentExecutionQueueItemId);
        Assert.Equal(nameof(PersonAdditionalLaborRoleAssignment), FormalLogicalAccountCause.Read(registration).AssignmentType);

        var resolved = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
        Assert.True(resolved.Outcome == "Resolved", resolved.Message);
        var continuation = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == FormalLogicalAccountCause.ContinuationSource);
        var allowed = PolicyAccessReconciliationCheckpoint.Read(continuation.ResultJson)!.PersonScopes[seed.Person.Id];
        Assert.Equal(seed.UnrelatedPermission.Id, Assert.Single(allowed.GrantTechnicalPermissionIds!));
        Assert.DoesNotContain(await db.AccessRemediationTasks.AsNoTracking().ToArrayAsync(),
            task => task.TechnicalPermissionId == seed.SourcePermission.Id || task.TechnicalPermissionId == seed.TargetPermission.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NestedTechnicalRoleCompositionRequiresItsCurrentContributingRoot()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture);
        await using var db = fixture.CreateContext();
        var requirement = await db.LaborRoleTechnicalRoleRequirements.SingleAsync();
        var child = await db.TechnicalRoles.SingleAsync(role => role.Id == requirement.TechnicalRoleId);
        var root = new TechnicalRole { Code = "REC-ROOT", Name = "Rol raíz asignado" };
        db.Add(root);
        await db.SaveChangesAsync();
        requirement.TechnicalRoleId = root.Id;
        var edge = new TechnicalRoleComposition { ReceivingTechnicalRoleId = root.Id, ContributingTechnicalRoleId = child.Id };
        db.Add(edge);
        db.Remove(await db.TechnicalRolePermissions.SingleAsync());
        (await db.Accounts.SingleAsync()).Status = "Inactive";
        db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();

        var service = new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db));
        var before = (await service.GetTechnicalRoleAsync(child.PublicId))!;
        var proposal = await service.SaveTechnicalRoleAsync(child.PublicId, PutTechnicalRoleRequest.From(before).ToSaveRequest() with
        {
            TechnicalPermissionIds = [seed.TargetPermission.PublicId],
            Reason = "Agregar un permiso a la composición técnica"
        });
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == proposal.ModelChangeTaskId);
        origin.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        Assert.Equal(seed.Person.Id, Assert.Single(await service.ApplyProposedModelByInternalTaskIdAsync(origin.Id)));

        var approved = (await ModelReconciliationCheckpointReader.ReadAsync(db, origin, default))!.PersonScopes[seed.Person.Id];
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Evaluar composición técnica aplicada",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: approved);
        Assert.True(result.Outcome == "PendingAccountResolution", result.Message);
        var cause = FormalLogicalAccountCause.Read(await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement));
        Assert.Equal(nameof(TechnicalRole), cause.AssignmentType);
        Assert.Equal(child.Id, cause.AssignmentId);
        Assert.Equal(seed.TargetPermission.Id, Assert.Single(cause.PermissionIds));

        origin.Status = ExecutionQueueStatuses.Completed;
        evaluation.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        Assert.True((await cause.ReadEffectiveScopeAsync(db, origin, null, default)).HasTechnicalTargets);

        db.Remove(edge);
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = requirement.LaborRoleId,
            TechnicalPermissionId = seed.TargetPermission.Id });
        await db.SaveChangesAsync();
        Assert.False((await cause.ReadEffectiveScopeAsync(db, origin, null, default)).HasTechnicalTargets);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LaborRoleCompositionRegistersOnlyTheAddedDestinationFromTheAppliedPopulation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        await using var db = fixture.CreateContext();
        var positionId = await db.OrganizationUnitPositions.Where(row => row.Id == seed.Source.OrganizationUnitPositionId)
            .Select(row => row.PositionId).SingleAsync();
        var role = await (from relation in db.PositionLaborRoles
                          join laborRole in db.LaborRoles on relation.LaborRoleId equals laborRole.Id
                          where relation.PositionId == positionId
                          select laborRole).SingleAsync();
        (await db.Accounts.SingleAsync()).Status = "Inactive";
        db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var service = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), audit,
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db), null!);
        var original = (await service.GetAsync(role.PublicId))!;
        await service.SaveAsync(role.PublicId, PutLaborRoleModelRequest.From(original).ToSaveRequest() with
        {
            TechnicalPermissionIds = [seed.SourcePermission.PublicId, seed.TargetPermission.PublicId]
        });
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LaborRoleModelApplication);
        origin.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var proposed = await db.AccessChangeEntitySnapshots.Where(item => item.ExecutionQueueItemId == origin.Id)
            .Select(item => item.AfterJson).SingleAsync();
        await new AccessImpactService(db, audit, null!, null!).ApplyLaborRoleModelChangeByInternalIdAsync(role.Id, proposed, origin.Id);
        var approved = (await ModelReconciliationCheckpointReader.ReadAsync(db, origin, default))!.PersonScopes[seed.Person.Id];
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var model = RecipientService(db);
        var result = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Evaluar la composición laboral aplicada",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: approved);
        Assert.True(result.Outcome == "PendingAccountResolution", result.Message);
        var cause = FormalLogicalAccountCause.Read(await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement));
        Assert.Equal(nameof(LaborRole), cause.AssignmentType);
        Assert.Equal(role.Id, cause.AssignmentId);
        Assert.Equal(seed.TargetPermission.Id, Assert.Single(cause.PermissionIds));
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());

        origin.Status = ExecutionQueueStatuses.Completed;
        evaluation.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        Assert.True((await cause.ReadEffectiveScopeAsync(db, origin, null, default)).HasTechnicalTargets);
    }
}
