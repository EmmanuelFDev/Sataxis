using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationUnitModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RetiredPairsAndContextualLinksStayHistoricalDuringMetadataSaveAndPairRecreation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        var retiredLink = await db.OrganizationUnitPositionLaborRoles.SingleAsync();
        db.Remove(retiredLink); await db.SaveChangesAsync();

        // Leer referencias históricas no puede reintroducir un vínculo retirado en la propuesta.
        await Service(db, data).UpdateAsync("unit", data.Unit.PublicId, Request(data, "name"));
        var metadataTask = await db.ExecutionQueueItems.SingleAsync();
        await ApproveAllAsync(db, data, metadataTask); await RunningAsync(db, metadataTask);
        await Service(db, data).ApplyModelByInternalTaskIdAsync(metadataTask.Id);
        Assert.Empty(await db.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        Assert.True((await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        metadataTask.Status = ExecutionQueueStatuses.Completed;
        data.Pair.IsDeleted = true; await db.SaveChangesAsync();

        var lifecycle = new SATAxis.Infrastructure.Operations.OrganizationUnitPositionLifecycleService(
            db, PartialUpdateSqlFixture.Audit(db), Tasks(db, data), null!);
        var result = await lifecycle.CreateBulkAsync(new(data.Unit.PublicId, [data.Position.PublicId], [data.Role.PublicId], "Asignación solicitada"));
        Assert.Equal(UseCaseHttpStatus.Created, result.Status);
        Assert.False(Assert.IsType<OrganizationUnitPositionCreateResponse>(result.Value).Saved);
        Assert.Empty(await db.OrganizationUnitPositions.ToArrayAsync());
        var creationTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id != metadataTask.Id);
        await ApproveAllAsync(db, data, creationTask); await RunningAsync(db, creationTask);
        await Service(db, data).ApplyModelByInternalTaskIdAsync(creationTask.Id);

        await using var verify = fixture.CreateContext();
        var newPair = await verify.OrganizationUnitPositions.SingleAsync();
        Assert.NotEqual(data.Pair.Id, newPair.Id);
        Assert.True((await verify.OrganizationUnitPositions.IgnoreQueryFilters().SingleAsync(x => x.Id == data.Pair.Id)).IsDeleted);
        var newLink = await verify.OrganizationUnitPositionLaborRoles.SingleAsync();
        Assert.NotEqual(retiredLink.Id, newLink.Id); Assert.Equal(newPair.Id, newLink.OrganizationUnitPositionId);
        Assert.True((await verify.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == retiredLink.Id)).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompleteEditorSnapshotPreservesAnExistingInactiveContextualRoleOnMetadataSave()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        data.Role.Status = "Inactive"; await db.SaveChangesAsync();
        var editor = new SATAxis.Infrastructure.Operations.OrganizationUnitPositionLifecycleService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, data), null!);
        var snapshot = Assert.IsType<OrganizationUnitPositionEditorSnapshotResponse>((await editor.GetEditorSnapshotAsync(data.Unit.PublicId)).Value);
        Assert.Equal(data.Role.PublicId, Assert.Single(Assert.Single(snapshot.Positions).LaborRoles).LaborRoleId);
        await Service(db, data).UpdateAsync("unit", data.Unit.PublicId, Request(data, "name") with
        { Positions = [new(data.Position.PublicId, [data.Role.PublicId])], PositionVersions = [new(data.Pair.PublicId, data.Pair.RowVersion)] });
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Single(await db.ApprovalWorkflows.ToArrayAsync());
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task); await Service(db, data).ApplyModelByInternalTaskIdAsync(task.Id);
        Assert.Equal(data.Role.Id, (await db.OrganizationUnitPositionLaborRoles.AsNoTracking().SingleAsync()).LaborRoleId);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task MixedUnitActivationOrContextualRoleAdditionCannotIntroduceSoDConflicts(bool activation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        data.Unit.Status = activation ? "Inactive" : "Active";
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        var platform = new TechnicalPlatform { Code = "TEC", Name = "Plataforma" };
        db.AddRange(application, platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "FUNCION", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ResourceType = TechnicalAccessResourceTypes.Function };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        var first = new TechnicalPermission { Code = "PRIMERO", Name = "Primero", ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, BusinessApplicationId = application.Id };
        var second = new TechnicalPermission { Code = "SEGUNDO", Name = "Segundo", ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, BusinessApplicationId = application.Id };
        db.AddRange(first, second); await db.SaveChangesAsync();
        db.AddRange(new PersonOrganizationalAssignment { PersonId = data.Person.Id, OrganizationUnitPositionId = data.Pair.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = data.Role.Id, TechnicalPermissionId = first.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = activation ? data.Role.Id : data.OtherRole.Id, TechnicalPermissionId = second.Id },
            new SoDRule { Code = "INCOMPATIBLES", Name = "Permisos incompatibles", TechnicalPlatformId = platform.Id, BusinessApplicationId = application.Id,
                FirstTechnicalPermissionId = first.Id, SecondTechnicalPermissionId = second.Id, IncompatibilityType = "MutuallyExclusivePermissions", Status = "Active" });
        await db.SaveChangesAsync();
        var command = Request(data, "name") with { Status = "Active", Positions = [new(data.Position.PublicId, activation ? [data.Role.PublicId] : [data.Role.PublicId, data.OtherRole.PublicId])],
            PositionVersions = [new(data.Pair.PublicId, data.Pair.RowVersion)] };
        await Service(db, data).UpdateAsync("unit", data.Unit.PublicId, command);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Single(PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes);
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, organizationUnits: Service(db, data), sodActivationGuard: new SoDActivationGuard(db));
        var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => handler.HandleAsync(new(item, QueuePayload.Parse(item.PayloadJson), new Runtime()), CancellationToken.None));
        Assert.Equal("SOD_ACTIVATION_CONFLICT", error.ErrorCode);
        await using var verify = fixture.CreateContext(); var unchanged = await verify.OrganizationUnits.SingleAsync(x => x.Id == data.Unit.Id);
        Assert.Equal("Original", unchanged.Name); Assert.Equal(activation ? "Inactive" : "Active", unchanged.Status);
        Assert.Single(await verify.OrganizationUnitPositionLaborRoles.ToArrayAsync()); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WholeUnitSavePublishesAuthoritativePairVersionsTogetherAfterWorkerApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        foreach (var policy in await db.ActionGovernancePolicies.ToArrayAsync())
        { policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        db.AddRange(
            new ActionGovernancePolicy { Code = "CREAR-CONTEXTUAL", Name = "Asignar Rol contextual directamente",
                EntityType = nameof(OrganizationUnitPositionLaborRole), OperationType = ExecutionOperationTypes.Create,
                ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active },
            new ActionGovernancePolicy { Code = "ELIMINAR-CONTEXTUAL", Name = "Retirar Rol contextual con aprobación",
                EntityType = nameof(OrganizationUnitPositionLaborRole), OperationType = ExecutionOperationTypes.Delete,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1,
                ApprovalLevels = [new() { UserId = data.Approver.PublicId }] });
        await db.SaveChangesAsync();
        var command = Request(data, "name") with { Status = "Inactive", Positions = [new(data.OtherPosition.PublicId, [data.OtherRole.PublicId])], PositionVersions = [new(data.Pair.PublicId, data.Pair.RowVersion)] };
        var model = Service(db, data);
        var response = Assert.IsType<OrganizationUnitSaveResponse>((await model.UpdateAsync("unit", data.Unit.PublicId, command)).Value);
        Assert.False(response.Saved); Assert.NotNull(response.GovernedTask); Assert.Null(response.PositionSnapshot);
        Assert.Equal(data.Pair.Id, (await db.OrganizationUnitPositions.AsNoTracking().SingleAsync()).Id);
        var task = await db.ExecutionQueueItems.SingleAsync();
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        await model.ApplyModelByInternalTaskIdAsync(task.Id);
        var pair = await db.OrganizationUnitPositions.AsNoTracking().SingleAsync();
        Assert.Equal(data.OtherPosition.Id, pair.PositionId); Assert.Equal(8, pair.RowVersion.Length);
        Assert.Equal(data.OtherRole.Id, (await db.OrganizationUnitPositionLaborRoles.AsNoTracking().SingleAsync(row => row.OrganizationUnitPositionId == pair.Id)).LaborRoleId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnitApplicationWithRealSoDGuardAllowsHeartbeatAndProgressBeforeBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; long id; const string worker = "Worker de Unidad completa";
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedAsync(setup); await Service(setup, data).UpdateAsync("unit", data.Unit.PublicId, Request(data, "name"));
            var task = await setup.ExecutionQueueItems.SingleAsync(); await ApproveAllAsync(setup, data, task); await RunningAsync(setup, task);
            task = await setup.ExecutionQueueItems.SingleAsync(); task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await setup.SaveChangesAsync(); id = task.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            await new SoDActivationGuard(business).ExecuteAsync(id, token => Service(business, data).ApplyModelByInternalTaskIdAsync(id, token), ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(id, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(id, worker, TimeSpan.FromMinutes(10), new(80, 1, 1, "Unidad aplicada"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompletePairSelectionRequiresAllOriginalVersionsAndRejectsStaleVersions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        var command = Request(data, "name") with { Positions = [new(data.Position.PublicId, [data.OtherRole.PublicId])] };
        await Assert.ThrowsAsync<ValidationException>(() => model.UpdateAsync("unit", data.Unit.PublicId, command));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.UpdateAsync("unit", data.Unit.PublicId, command with { PositionVersions = [] }));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.UpdateAsync("unit", data.Unit.PublicId, command with { PositionVersions = [new(data.Pair.PublicId, new byte[8])] }));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("role"), InlineData("pair"), InlineData("parent")]
    public async Task ChangedDependenciesPreventApplyingTheWholeUnitProposal(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        await model.UpdateAsync("unit", data.Unit.PublicId, Request(data, "move") with { Positions = [new(data.Position.PublicId, [data.OtherRole.PublicId])], PositionVersions = [new(data.Pair.PublicId, data.Pair.RowVersion)] });
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        await using (var concurrent = fixture.CreateContext())
        {
            if (change == "role") (await concurrent.LaborRoles.SingleAsync(x => x.Id == data.OtherRole.Id)).Name = "Cambio concurrente";
            else if (change == "parent") (await concurrent.OrganizationUnits.SingleAsync(x => x.Id == data.Parent.Id)).Name = "Cambio concurrente";
            else (await concurrent.OrganizationUnitPositions.SingleAsync()).UpdatedAt = DateTimeOffset.UtcNow;
            await concurrent.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalTaskIdAsync(task.Id));
        Assert.Null((await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == data.Unit.Id)).ParentOrganizationUnitId);
        Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
    }
}
