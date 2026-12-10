using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InactiveSquadAcceptsRoleAndPersonAndActivationReconcilesThePreparedAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var squad = await db.AgileSquads.SingleAsync();
        var tribe = await db.AgileTribes.SingleAsync();
        squad.Status = "Inactivo";
        tribe.Status = "Inactivo";
        var role = await db.AgileRoles.SingleAsync();
        var person = await db.Persons.SingleAsync(x => x.EmployeeNumber == "P2");
        var permission = (await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 1)).Single();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = permission.ConnectorId });
        await db.SaveChangesAsync();

        var service = Service(db);
        var calculation = new EffectiveAccessCalculationService(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var queue = new ExecutionQueueService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation,
            new AccessGovernancePolicyService(db), audit, queue);
        var impact = new AccessImpactService(db, audit, calculation, null!, recipients);

        async Task<ExecutionQueueItem> StartAsync(string entityType)
        {
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == entityType);
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            return task;
        }

        async Task<string> ProposedAsync(long taskId)
            => await db.AccessChangeEntitySnapshots.Where(x => x.ExecutionQueueItemId == taskId)
                .Select(x => x.AfterJson).SingleAsync();

        var configured = await service.AddStructureRoleConfigurationAsync(new("Squad", squad.PublicId, role.PublicId,
            null, null, [], [permission.PublicId], "Preparar Rol del Squad inactivo"));
        var configTask = await StartAsync(nameof(AgileStructureRoleConfiguration));
        await impact.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configured.InternalId, await ProposedAsync(configTask.Id), configTask.Id);
        await queue.CompleteByInternalIdAsync(configTask.Id, new(true, configTask.ResultJson));
        Assert.Equal("Activo", (await db.AgileStructureRoleConfigurations.AsNoTracking().SingleAsync()).Status);
        Assert.Single(await new AgileGovernanceStore(db).QueryAsync(AgileReadModel.CompatibleRoles,
            new Dictionary<string, object?> { ["@structureType"] = "Squad", ["@structureCode"] = squad.Code }));

        var now = DateTimeOffset.UtcNow;
        var start = now.AddMinutes(-5);
        var preview = await service.GetAssignmentContextValidityAsync("Squad", squad.PublicId, role.PublicId);
        Assert.True(preview.StructureInactive);
        Assert.Null(preview.EffectiveValidity);
        var assigned = await service.CreatePersonAgileRoleAssignmentAsync(new(person.PublicId, "Squad", squad.PublicId,
            role.PublicId, "Permanente", start, null, "Preparar integrante del Squad inactivo"));
        Assert.Null(assigned.EffectiveValidity);
        var assignmentTask = await StartAsync(nameof(PersonAgileRoleAssignment));
        var applied = await impact.ApplyPersonAgileRoleAssignmentByInternalIdAsync(assigned.InternalId,
            new(Execute: true, DryRun: false, InternalOriginExecutionQueueItemId: assignmentTask.Id));
        Assert.True(applied?.Success);
        await queue.CompleteByInternalIdAsync(assignmentTask.Id, new(true, assignmentTask.ResultJson));
        Assert.Equal("Activo", (await db.PersonAgileRoleAssignments.AsNoTracking().SingleAsync()).Status);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.DoesNotContain((await calculation.CalculateAsync(person.Id, now))!.Permissions,
            x => x.AccessId == permission.Id && x.Expected);
        Assert.Null(Assert.Single((await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Squad",
            squad.PublicId, null, 1, 10)).Items).EffectiveValidity);

        // El Squad se puede activar una vez activa su Tribe.
        tribe.Status = "Activo";
        await db.SaveChangesAsync();
        var model = (await service.GetStructureAsync("Squad", squad.PublicId))!;
        await service.SaveStructureAsync("Squad", squad.PublicId, AgileStructureUpdateContract.FromModel(model) with
        {
            Status = "Activo", Reason = "Activar el Squad preparado"
        });
        var activationTask = await StartAsync(nameof(AgileSquad));
        await impact.ApplyAgileStructureChangeByInternalIdAsync("Squad", squad.Id, await ProposedAsync(activationTask.Id), activationTask.Id);
        var receipt = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == activationTask.Id);
        var scope = PolicyAccessReconciliationCheckpoint.Read(receipt.ResultJson)!.PersonScopes[person.Id];
        Assert.Equal(permission.Id, Assert.Single(scope.GrantTechnicalPermissionIds!));
        Assert.Contains((await calculation.CalculateAsync(person.Id, now))!.Permissions,
            x => x.AccessId == permission.Id && x.Expected);
        var effective = Assert.Single((await service.SearchPersonAgileRoleAssignmentsAsync(person.PublicId, "Squad",
            squad.PublicId, null, 1, 10)).Items);
        Assert.Equal(start, effective.ValidFrom);
        Assert.True(effective.EffectiveValidity?.Contains(now));
    }
}
