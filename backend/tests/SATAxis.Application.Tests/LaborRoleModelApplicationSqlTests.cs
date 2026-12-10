using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class LaborRoleModelApplicationSqlTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [LiveSqlServerTheory, InlineData(true), InlineData(false), Trait("Category", "LiveConnector")]
    public async Task LaborModelConfirmsScopeAtomicallyWithoutBlockingWorkerAndPreservesItOnRetry(bool logicalRole)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        Assert.False(db.Database.HasPendingModelChanges());
        await AssignAsync(db, seed.People[0], seed.Labor);
        var historicRole = new LaborRoleTechnicalRoleRequirement { LaborRoleId = seed.Labor.Id, TechnicalRoleId = seed.Technical.Id, IsDeleted = true };
        var historicPermission = new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Labor.Id, TechnicalPermissionId = seed.Permissions[0].Id, IsDeleted = true };
        db.AddRange(historicRole, historicPermission); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var task = await ProposeAsync(db, seed, logicalRole);
        var registered = task.ResultJson;
        Assert.False(PolicyAccessReconciliationCheckpoint.Read(registered)!.PopulationResolved);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PolicyAccessReconciliationExecutionScopeService(db)
            .ReadOriginScopeAsync(task.Id, seed.People[0].Id, default));
        await AssignAsync(db, seed.People[1], seed.Labor);
        (await db.TechnicalConnections.SingleAsync()).ConfigurationJson = "{\"server\":\"corregido.example.invalid\"}";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, task, new FailingAudit()));
        db.ChangeTracker.Clear();
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await db.LaborRoleTechnicalRoleRequirements.ToArrayAsync());
        Assert.Empty(await db.LaborRoleTechnicalPermissionRequirements.ToArrayAsync());
        Assert.Equal(registered, (await db.ExecutionQueueItems.SingleAsync()).ResultJson);
        var transactionDuration = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ApplyAsync(db, task, ct: ct);
            await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var queue = new ExecutionQueueService(progressDb);
            await queue.HeartbeatByInternalIdAsync(task.Id, "worker-rol-laboral", TimeSpan.FromMinutes(10), timeout.Token);
            var progress = await queue.UpdateOwnedProgressByInternalIdAsync(task.Id, "worker-rol-laboral", TimeSpan.FromMinutes(10),
                new(53, 0, 2, "Modelo confirmado durante la transacción de prueba", "labor-v1"), timeout.Token);
            Assert.Equal(53, progress!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Transacción de aplicación, heartbeat y progreso por otra conexión: {transactionDuration.Elapsed.TotalMilliseconds:F0} ms.");
        db.ChangeTracker.Clear();
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(snapshot.AppliedAt);
        Assert.True(await db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters().AnyAsync(x => x.Id == historicRole.Id && x.IsDeleted));
        Assert.True(await db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().AnyAsync(x => x.Id == historicPermission.Id && x.IsDeleted));
        await using (var duplicate = fixture.CreateContext())
        {
            if (logicalRole) duplicate.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = seed.Labor.Id, TechnicalRoleId = seed.Technical.Id });
            else duplicate.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Labor.Id, TechnicalPermissionId = seed.Permissions[0].Id });
            await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());
        }
        var frozen = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!;
        Assert.Equal(seed.People.Take(2).Select(x => x.Id).Order(), frozen.PersonScopes.Keys.Order());
        Assert.All(frozen.PersonScopes.Values, scope => Assert.Equal(new[] { seed.Permissions[0].Id }, scope.GrantTechnicalPermissionIds));
        var dto = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        Assert.True(PolicyAccessReconciliationCheckpoint.Read(dto.ResultJson)!.PopulationResolved);
        Assert.Equal(JsonSerializer.Serialize(PolicyAccessReconciliationCheckpoint.Read(registered)), JsonSerializer.Serialize(
            PolicyAccessReconciliationCheckpoint.Read((await db.ExecutionQueueItems.SingleAsync()).ResultJson)));
        var version = (await db.LaborRoles.SingleAsync()).RowVersion.ToArray();
        await AssignAsync(db, seed.People[2], seed.Labor);
        (await db.ExecutionQueueItems.SingleAsync()).ResultJson = "{}";
        if (logicalRole) db.Add(new TechnicalRolePermission { TechnicalRoleId = seed.Technical.Id, TechnicalPermissionId = seed.Permissions[1].Id });
        await db.SaveChangesAsync(); await ApplyAsync(db, task); db.ChangeTracker.Clear();
        Assert.Equal(version, (await db.LaborRoles.SingleAsync()).RowVersion);
        Assert.Equal(JsonSerializer.Serialize(frozen), JsonSerializer.Serialize(PolicyAccessReconciliationCheckpoint.Read(
            (await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson)));
        var appliedAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyLaborRoleModelChange");
        Assert.Equal("Se comprueba la procedencia del Motivo del Rol Laboral.", appliedAudit.Justification);
        using (var reasonContext = JsonDocument.Parse(appliedAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId.ToString(), reasonContext.RootElement.GetProperty("originTaskId").GetString());
        snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); snapshot.ApplicationCheckpointJson = null; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, task));
    }

    [LiveSqlServerTheory, InlineData("Job"), InlineData("Identity"), InlineData("DryRun"), InlineData("Execute"),
        InlineData("Version"), InlineData("Composition"), Trait("Category", "LiveConnector")]
    public async Task LaborModelRejectsUnrelatedCommandsAndChangedAuthorityBeforeApplying(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var task = await ProposeAsync(db, seed, true);
        var payload = JsonNode.Parse(task.PayloadJson)!.AsObject();
        if (change == "Job") task.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        if (change == "Identity") payload["entityId"] = seed.Labor.Id + 1;
        if (change == "DryRun") payload["dryRun"] = true;
        if (change == "Execute") payload["execute"] = false;
        if (change == "Version") (await db.LaborRoles.SingleAsync()).Description = "Edición concurrente";
        if (change == "Composition") db.Add(new TechnicalRolePermission { TechnicalRoleId = seed.Technical.Id, TechnicalPermissionId = seed.Permissions[1].Id });
        task.PayloadJson = payload.ToJsonString(); await db.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ApplyAsync(db, task));
        db.ChangeTracker.Clear(); Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
        Assert.Empty(await db.LaborRoleTechnicalRoleRequirements.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == task.Id).ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task LaborCreationPreservesReservedVersionAndRetry(bool concurrentChange)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var created = await Models(db).SaveAsync(null, new("NUEVO", "Alta pendiente", "", "Medium", "Active", [], [], null, null));
        Assert.Equal("Pending", created.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
        if (concurrentChange)
        {
            await using var other = fixture.CreateContext(); (await other.LaborRoles.SingleAsync()).Description = "No sobrescribir";
            await other.SaveChangesAsync();
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyAsync(db, task));
            Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
        }
        else
        {
            await ApplyAsync(db, task); var version = (await db.LaborRoles.AsNoTracking().SingleAsync()).RowVersion;
            await ApplyAsync(db, task); Assert.Equal(version, (await db.LaborRoles.AsNoTracking().SingleAsync()).RowVersion);
            Assert.True(PolicyAccessReconciliationCheckpoint.Read((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson)!.PopulationResolved);
        }
    }

    private static LaborRoleModelService Models(SataxisDbContext db, ICurrentSysUserService? actor = null) => new(db,
        new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db),
        new AccessChangeTaskApplicationService(db, actor ?? PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db), null!);

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task LaborReconciliationCannotUseOperationalResultsWithoutAnAppliedSnapshot(bool missingSnapshot)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        await AssignAsync(db, seed.People[0], seed.Labor); var task = await ProposeAsync(db, seed, true);
        var registered = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!;
        task.ResultJson = (registered with { PopulationResolved = true }).Write("{}");
        if (missingSnapshot) (await db.AccessChangeEntitySnapshots.SingleAsync()).IsDeleted = true;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PolicyAccessReconciliationExecutionScopeService(db)
            .ReadOriginScopeAsync(task.Id, seed.People[0].Id, default));
        var dto = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var projected = PolicyAccessReconciliationCheckpoint.Read(dto.ResultJson);
        if (missingSnapshot) Assert.Null(projected); else Assert.False(projected!.PopulationResolved);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db),
            new EffectiveAccessCalculationService(db), null!).ReconcilePersonAccessByInternalIdAsync(seed.People[0].Id,
                new(Execute: true, DryRun: false, Reason: "Comprobar autoridad antes de reconciliar", InternalOriginExecutionQueueItemId: task.Id)));
        Assert.Empty(await db.LaborRoleTechnicalRoleRequirements.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LaborPendingCommandAndExistingChildrenStillBlockMutationWithoutBlockingWorkerProgress()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var task = await ProposeAsync(db, seed, true);
        var models = Models(db); var current = (await models.GetAsync(seed.Labor.PublicId))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => models.SaveAsync(seed.Labor.PublicId,
            PutLaborRoleModelRequest.From(current).ToSaveRequest() with { Name = "No reemplazar la propuesta pendiente" }));
        db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, QueueName = ExecutionQueueNames.IamAccess,
            EntityType = nameof(Person), EntityId = seed.People[0].Id, ParentExecutionQueueItemId = task.Id, PayloadJson = "{}" });
        await db.SaveChangesAsync();
        var transactionDuration = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, task, ct: ct));
            Assert.Contains("ya tiene hijos", failure.Message);
            await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var queue = new ExecutionQueueService(progressDb);
            await queue.HeartbeatByInternalIdAsync(task.Id, "worker-rol-laboral", TimeSpan.FromMinutes(10), timeout.Token);
            Assert.NotNull(await queue.UpdateOwnedProgressByInternalIdAsync(task.Id, "worker-rol-laboral", TimeSpan.FromMinutes(10),
                new(21, 0, 1, "Dependencia todavía bloqueante", "dependencia-v1"), timeout.Token));
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Transacción con dependencia bloqueante, heartbeat y progreso por otra conexión: {transactionDuration.Elapsed.TotalMilliseconds:F0} ms.");
        Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
        Assert.Empty(await db.LaborRoleTechnicalRoleRequirements.ToArrayAsync());
    }

    private static async Task ApplyAsync(SataxisDbContext db, ExecutionQueueItem task, IAuditWriter? audit = null, CancellationToken ct = default)
    {
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id, ct);
        await new AccessImpactService(db, audit ?? PartialUpdateSqlFixture.Audit(db), null!, null!)
            .ApplyLaborRoleModelChangeByInternalIdAsync(task.EntityId!.Value, snapshot.AfterJson, task.Id, ct);
    }

    private static async Task<ExecutionQueueItem> ProposeAsync(SataxisDbContext db, Seed seed, bool logicalRole)
    {
        var model = Models(db); var before = (await model.GetAsync(seed.Labor.PublicId))!;
        await model.SaveAsync(seed.Labor.PublicId, PutLaborRoleModelRequest.From(before).ToSaveRequest() with
        { TechnicalRoleIds = logicalRole ? [seed.Technical.PublicId] : [], TechnicalPermissionIds = logicalRole ? [] : [seed.Permissions[0].PublicId],
            Reason = "Se comprueba la procedencia del Motivo del Rol Laboral." });
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
        task.LockedByWorkerName = "worker-rol-laboral"; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync(); return task;
    }

    private static async Task AssignAsync(SataxisDbContext db, Person person, LaborRole labor)
    {
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
    }

    private static async Task<Seed> SeedAsync(SataxisDbContext db)
    {
        var labor = new LaborRole { Code = "LABOR", Name = "Rol Laboral" };
        var technical = new TechnicalRole { Code = "TECNICO", Name = "Contenedor lógico" };
        var people = Enumerable.Range(1, 3).Select(index => new Person { EmployeeNumber = "PERSONA" + index, FirstName = "Persona", LastName = index.ToString(), EmploymentStatus = "Active" }).ToArray();
        var platform = new TechnicalPlatform { Code = "PLATAFORMA", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(labor, technical, platform, application, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        db.AddRange(people); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión", Type = TechnicalConnectionTypes.ActiveDirectoryLdap, TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource { Code = "RECURSO", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "FICTICIO", ExternalReferenceType = "SamAccountName", BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id };
        db.AddRange(resource, new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id }); await db.SaveChangesAsync();
        var permissions = Enumerable.Range(1, 2).Select(index => new TechnicalPermission { Code = "PERMISO" + index, Name = "Permiso " + index,
            BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" }).ToArray();
        db.AddRange(permissions); await db.SaveChangesAsync();
        db.Add(new TechnicalRolePermission { TechnicalRoleId = technical.Id, TechnicalPermissionId = permissions[0].Id });
        await db.SaveChangesAsync(); return new(labor, technical, people, permissions);
    }

    private sealed record Seed(LaborRole Labor, TechnicalRole Technical, Person[] People, TechnicalPermission[] Permissions);
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null, string? message = null,
            string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría de prueba; debe revertir modelo y población.");
    }
}
