using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(ExecutionQueueStatuses.Paused), InlineData(ExecutionQueueStatuses.Failed), Trait("Category", "LiveConnector")]
    public async Task RetryingTheSameContextualSaveKeepsItsTaskApprovalsAndOriginalEvidence(string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var command = await PrepareFormalModelCaseAsync(db, "Context", approvals: true); var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = status; await db.SaveChangesAsync(); var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        var original = snapshot.ApplicationCheckpointJson; var flows = await db.ApprovalWorkflows.CountAsync();
        var service = new OrganizationUnitPositionLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new Actor(command.Requester)), null!);
        var model = Assert.IsType<OrganizationUnitPositionLaborRoleModel>((await service.SyncLaborRolesAsync(command.Seed.Pairs[0].PublicId,
            new([command.Seed.Roles[1].PublicId]) { RowVersion = command.Seed.Pairs[0].RowVersion,
                OperationReason = GovernedModelUpdateIntent.ReadReason(task) })).Value);
        Assert.Equal(task.PublicId, model.ReconciliationTaskId); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(flows, await db.ApprovalWorkflows.CountAsync()); Assert.Equal(original, (await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ContextualSaveSurvivesDescriptiveMaintenanceOfItsUnchangedReferences()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var command = await PrepareFormalModelCaseAsync(db, "Context");
        (await db.OrganizationUnits.SingleAsync(x => x.Id == command.Seed.Pairs[0].OrganizationUnitId)).Name += " corregida";
        (await db.Positions.SingleAsync()).Name += " corregida"; (await db.LaborRoles.SingleAsync(x => x.Id == command.Seed.Roles[1].Id)).Name += " corregido";
        await db.SaveChangesAsync(); var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyFormalModelCaseAsync(db, command)).Status); db.ChangeTracker.Clear();
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(new[] { command.Seed.Permissions[1].Id },
            PolicyAccessReconciliationCheckpoint.Read((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson)!.PersonScopes[command.Seed.People[0].Id].GrantTechnicalPermissionIds);
    }

    public static IEnumerable<object[]> FormalPendingDependencies() =>
        from path in new[] { "LinkThenRoot", "RootThenLink", "LinkThenUnit", "UnitThenLink", "PairThenDelete", "UnitThenPairDelete" }
        from status in new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Failed } select new object[] { path, status };

    [LiveSqlServerTheory, MemberData(nameof(FormalPendingDependencies)), Trait("Category", "LiveConnector")]
    public async Task FormalPendingOrFailedChangesCannotBeBypassedThroughAnotherEntry(string path, string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        FormalModelCase command;
        if (path == "RootThenLink")
        {
            var seeded = await SeedAsync(db); var (requester, approver) = await ActorsAsync(db);
            var task = await ProposeAsync(db, seeded); command = new("Position", seeded, task.Id, seeded.Position.Id, requester, approver);
        }
        else command = await PrepareFormalModelCaseAsync(db,
            path is "UnitThenLink" or "UnitThenPairDelete" ? "Unit" : path == "PairThenDelete" ? "Context" : "LinkCreate", initiallyAssigned: false);
        var pending = await db.ExecutionQueueItems.SingleAsync(); pending.Status = status; await db.SaveChangesAsync();
        var seed = command.Seed; var actor = new Actor(command.Requester); var tasks = new AccessChangeTaskApplicationService(db, actor);
        var audit = PartialUpdateSqlFixture.Audit(db); var relationships = new FormalOrganizationRelationshipLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db), null!);
        UseCaseResponse? response = null; var error = await Record.ExceptionAsync(async () =>
        {
            if (path == "LinkThenRoot")
            {
                var models = Models(db, actor); var current = (await models.GetAsync(seed.Position.PublicId))!;
                await models.SaveAsync(current.Id, new(current.Code, "Otro nombre", current.Description, current.Criticality,
                    current.Status, current.LaborRoles.Select(x => x.Id).ToArray(), current.RowVersion, "Editar atributos"));
            }
            else if (path is "RootThenLink" or "UnitThenLink") response = await relationships.SavePositionLaborRoleAsync(null,
                new(seed.Position.PublicId, seed.Roles[4].PublicId, "Active") { OperationReason = "Intento de cambio con una propuesta pendiente" });
            else if (path == "LinkThenUnit")
            {
                var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
                response = await new OrganizationTreeAdministrationService(db, null!, tasks, audit).UpdateAsync("unit", unit.PublicId,
                    (await FormalUnitRequestAsync(db, seed)) with { Name = "Otro nombre" });
            }
            else
            {
                db.Add(new ActionGovernancePolicy { Code = "BAJA", Name = "Baja inmediata de la pareja", EntityType = nameof(OrganizationUnitPosition),
                    OperationType = ExecutionOperationTypes.Delete, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
                await db.SaveChangesAsync();
                response = await new OrganizationUnitPositionLifecycleService(db, audit, tasks, relationships).DeleteAsync(seed.Pairs[0].PublicId,
                    operationReason: "Intento de baja con una propuesta pendiente");
            }
        });
        Assert.True(error is InvalidOperationException || response is not null && (int)response.Status == 409,
            $"Error: {error?.GetType().Name}: {error?.Message}. Respuesta: {response?.Status}.");
        db.ChangeTracker.Clear(); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal("Posición", (await db.Positions.SingleAsync(x => x.Id == seed.Position.Id)).Name);
        Assert.True(await db.OrganizationUnitPositions.AnyAsync(x => x.Id == seed.Pairs[0].Id));
        Assert.True(await db.PositionLaborRoles.AnyAsync(x => x.PositionId == seed.Position.Id && x.LaborRoleId == seed.Roles[0].Id && x.Status == "Active"));
    }

    [LiveSqlServerTheory, InlineData("Future"), InlineData("Expired"), InlineData("Inactive"), InlineData("RetainedInactive"), Trait("Category", "LiveConnector")]
    public async Task ContextualModelDoesNotActivateOrReconcileAnIneffectiveRetainedSource(string state)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); await AssignAsync(db, seed, 0); var link = await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == seed.Pairs[0].Id);
        if (state == "Future") link.ValidFrom = DateTimeOffset.UtcNow.AddDays(10);
        else if (state == "Expired") link.ValidTo = DateTimeOffset.UtcNow.AddDays(-1);
        else link.Status = "Inactive";
        await db.SaveChangesAsync(); var version = link.RowVersion.ToArray(); var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
        var lifecycle = new OrganizationUnitPositionLifecycleService(db, PartialUpdateSqlFixture.Audit(db), tasks, null!);
        await lifecycle.SyncLaborRolesAsync(seed.Pairs[0].PublicId, new(state == "RetainedInactive"
            ? [seed.Roles[1].PublicId, seed.Roles[2].PublicId] : [seed.Roles[1].PublicId]) { RowVersion = seed.Pairs[0].RowVersion });
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task); var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyLaborRoleChangeByInternalIdAsync(seed.Pairs[0].Id, snapshot.AfterJson, task.Id)).Status);
        db.ChangeTracker.Clear(); var checkpoint = PolicyAccessReconciliationCheckpoint.Read((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson)!;
        var scope = checkpoint.PersonScopes[seed.People[0].Id]; Assert.Equal(new[] { seed.Permissions[1].Id }, scope.GrantTechnicalPermissionIds);
        Assert.Empty(scope.RemovedTechnicalPermissionIds!); Assert.DoesNotContain(seed.Permissions[0].Id, scope.TechnicalPermissionIds);
        if (state == "RetainedInactive")
        {
            var kept = await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.Id == link.Id); Assert.Equal("Inactive", kept.Status); Assert.Equal(version, kept.RowVersion);
        }
    }
}
