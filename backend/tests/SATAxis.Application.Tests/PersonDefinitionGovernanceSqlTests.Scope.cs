using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task TechnicalAssignmentRetryRequiresAnEffectiveSourceAndDoesNotReopenItsModelGovernance(bool applied)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (_, _, role) = await CatalogAsync(db);
        var person = Existing("CONTINUE"); db.Add(person); await db.SaveChangesAsync();
        if (applied) db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = role.Id, Notes = "Definición ya aplicada" });
        var queue = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.LaborRoleAssignment,
            OperationType = ExecutionOperationTypes.AssignRelation, Status = ExecutionQueueStatuses.Running,
            EntityType = nameof(Person), EntityId = person.Id, PayloadJson = System.Text.Json.JsonSerializer.Serialize(new {
                personId = person.Id, laborRoleId = role.Id, personIds = new[] { person.Id } }) };
        db.Add(queue); await db.SaveChangesAsync();
        await new AdditionalLaborRoleReconciliationCheckpointService(db).CaptureAsync(queue, default);
        var before = applied ? (await db.PersonAdditionalLaborRoleAssignments.AsNoTracking().SingleAsync()).RowVersion : null;
        var audit = PartialUpdateSqlFixture.Audit(db);
        var calculation = new Infrastructure.Services.EffectiveAccessCalculationService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation,
            new AccessGovernancePolicyService(db), audit);
        var impact = new Infrastructure.Services.AccessImpactService(db, audit, calculation, null!, recipients, modelTasks: Tasks(db));
        var request = new AccessImpactRequest(Reason: "Continuar sólo los accesos", InternalOriginExecutionQueueItemId: queue.Id);
        if (!applied)
            await Assert.ThrowsAsync<InvalidOperationException>(() => impact.AssignLaborRoleByInternalIdAsync(person.Id, role.Id, request));
        else
        {
            Assert.True((await impact.AssignLaborRoleByInternalIdAsync(person.Id, role.Id, request))!.Success);
            Assert.True((await impact.AssignLaborRoleByInternalIdAsync(person.Id, role.Id, request))!.Success);
            var after = await db.PersonAdditionalLaborRoleAssignments.AsNoTracking().SingleAsync();
            Assert.Equal(before, after.RowVersion); Assert.Equal("Definición ya aplicada", after.Notes);
        }
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AdditionalRoleKeepsItsFrozenTargetsAfterAnAuthorizedConnectionCorrection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db); await PoliciesAsync(db, approver);
        var (_, _, role) = await CatalogAsync(db); var otherRole = new LaborRole { Code = "OTHER", Name = "Rol ajeno al cambio" };
        var person = Existing("SCOPE"); var platform = new TechnicalPlatform { Code = "P", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "A", Name = "Aplicación" }; db.AddRange(person, otherRole, platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "C", Name = "Conexión", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap, ConfigurationJson = "{\"host\":\"original.example.invalid\"}" };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "C", Name = "Conector", TechnicalConnectionId = connection.Id };
        var first = new TechnicalAccessResource { Code = "FIRST", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ExternalReference = "Primero" };
        var second = new TechnicalAccessResource { Code = "SECOND", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ExternalReference = "Segundo" };
        db.AddRange(connector, first, second); await db.SaveChangesAsync();
        var wanted = new TechnicalPermission { Code = "WANTED", Name = "Solicitado", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = first.Id };
        var unrelated = new TechnicalPermission { Code = "UNRELATED", Name = "Ajeno", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = second.Id };
        db.AddRange(wanted, unrelated); await db.SaveChangesAsync();
        db.AddRange(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = role.Id, TechnicalPermissionId = wanted.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = otherRole.Id, TechnicalPermissionId = unrelated.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = otherRole.Id }); await db.SaveChangesAsync();
        await Impact(db, requester).AssignLaborRoleAsync(person.PublicId, role.PublicId, new(Reason: "Sólo este Rol"));
        var task = await db.ExecutionQueueItems.SingleAsync();
        var frozen = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes[person.Id];
        Assert.Equal(new[] { wanted.Id }, frozen.GrantTechnicalPermissionIds); Assert.Empty(frozen.RemovedTechnicalPermissionIds!);
        connection = await db.TechnicalConnections.SingleAsync(); connection.ConfigurationJson = "{\"host\":\"corregido.example.invalid\"}";
        connector = await db.Connectors.SingleAsync(); connector.OperationalConfigurationJson = "{\"mappingCorrection\":true}";
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo el mismo destino", flow.PublicId))).Status);
        await RunHandlerAsync(db, task.Id, requester);
        var child = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == task.Id);
        var applied = PolicyAccessReconciliationCheckpoint.Read(child.ResultJson)!.PersonScopes[person.Id];
        Assert.Equal(frozen.TechnicalPermissionIds, applied.TechnicalPermissionIds);
        Assert.Equal(new[] { wanted.Id }, applied.GrantTechnicalPermissionIds); Assert.DoesNotContain(unrelated.Id, applied.TechnicalPermissionIds);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }
}
