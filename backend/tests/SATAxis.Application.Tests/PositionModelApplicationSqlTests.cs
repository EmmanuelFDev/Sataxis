using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [LiveSqlServerTheory, InlineData(0), InlineData(1), Trait("Category", "LiveConnector")]
    public async Task PositionConfirmsCurrentPopulationAndOnlyChangedGeneralTargetsWithoutBlockingWorker(int initiallyAssigned)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        if (initiallyAssigned == 1) await AssignAsync(db, seed, 0);
        var task = await ProposeAsync(db, seed);
        Assert.False(PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PopulationResolved);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PolicyAccessReconciliationExecutionScopeService(db)
            .ReadOriginScopeAsync(task.Id, seed.People[0].Id, default));
        for (var index = initiallyAssigned; index < 2; index++) await AssignAsync(db, seed, index);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Models(db, audit: new FailingAudit()).ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
        Assert.Equal(seed.Roles[0].Id, (await db.PositionLaborRoles.SingleAsync()).LaborRoleId);
        var duration = System.Diagnostics.Stopwatch.StartNew();
        var people = await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var actual = await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct);
            await AssertProgressAsync(fixture, task.Id); return actual;
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Transacción de Posición con heartbeat y progreso por otra conexión: {duration.Elapsed.TotalMilliseconds:F0} ms.");
        Assert.Equal(seed.People.Take(2).Select(x => x.Id).Order(), people);
        var appliedAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyPositionLaborRoleModel");
        Assert.Equal("Cambio solicitado", appliedAudit.Justification);
        using (var reasonContext = JsonDocument.Parse(appliedAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId.ToString(), reasonContext.RootElement.GetProperty("originTaskId").GetString());
        db.ChangeTracker.Clear(); var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        var scope = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!;
        Assert.All(scope.PersonScopes.Values, individual =>
        {
            Assert.Equal(new[] { seed.Permissions[1].Id }, individual.GrantTechnicalPermissionIds);
            Assert.Equal(new[] { seed.Permissions[0].Id }, individual.RemovedTechnicalPermissionIds);
            Assert.DoesNotContain(seed.Permissions[2].Id, individual.TechnicalPermissionIds);
            Assert.DoesNotContain(seed.Permissions[4].Id, individual.TechnicalPermissionIds);
        });
        var frozen = snapshot.ApplicationCheckpointJson; var version = (await db.Positions.SingleAsync()).RowVersion.ToArray();
        await AssignAsync(db, seed, 2);
        (await db.TechnicalConnections.SingleAsync()).ConfigurationJson = "{\"server\":\"corregido.example.invalid\",\"port\":636}";
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Roles[1].Id, TechnicalPermissionId = seed.Permissions[4].Id });
        (await db.ExecutionQueueItems.SingleAsync()).ResultJson = "{}"; await db.SaveChangesAsync();
        Assert.Equal(people, await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); Assert.Equal(version, (await db.Positions.SingleAsync()).RowVersion);
        Assert.Equal(frozen, (await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
        Assert.True(PolicyAccessReconciliationCheckpoint.Read((await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!.ResultJson)!.PopulationResolved);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task PositionMixedStateAndCompositionWaitForIndependentFlowsAndUseTheCorrectSide(bool activating)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        seed.Position.Status = activating ? "Inactive" : "Active";
        var (requester, approver) = await ActorsAsync(db);
        foreach (var operation in new[] { ExecutionOperationTypes.UpdateAttributes, activating ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate })
            db.Add(Policy(nameof(Position), operation, approver));
        await AssignAsync(db, seed, 0); await db.SaveChangesAsync();
        var task = await ProposeAsync(db, seed, new Actor(requester), activating ? "Active" : "Inactive");
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, flows.Length); var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        await decisions.ApproveAsync(task.PublicId, new("Primer flujo revisado", flows[0].PublicId));
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); Assert.Equal(activating ? "Inactive" : "Active", (await db.Positions.SingleAsync()).Status);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        await decisions.ApproveAsync(task.PublicId, new("Segundo flujo revisado", flows[1].PublicId));
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var flowsBefore = JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().ToArrayAsync());
        var people = activating
            ? await new SoDActivationGuard(db).ExecuteAsync(task.Id, ct => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct))
            : await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
        Assert.Equal(new[] { seed.People[0].Id }, people);
        var scope = PolicyAccessReconciliationCheckpoint.Read((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson)!.PersonScopes[seed.People[0].Id];
        var expected = new[] { seed.Permissions[activating ? 1 : 0].Id, seed.Permissions[2].Id }.Order();
        Assert.Equal(expected, scope.TechnicalPermissionIds.Order());
        Assert.Equal(expected, (activating ? scope.GrantTechnicalPermissionIds! : scope.RemovedTechnicalPermissionIds!).Order());
        Assert.Empty(activating ? scope.RemovedTechnicalPermissionIds! : scope.GrantTechnicalPermissionIds!);
        Assert.DoesNotContain(seed.Permissions[3].Id, scope.TechnicalPermissionIds);
        Assert.DoesNotContain(seed.Permissions[4].Id, scope.TechnicalPermissionIds);
        Assert.Equal(seed.Roles[1].Id, (await db.PositionLaborRoles.SingleAsync()).LaborRoleId);
        Assert.Equal(flowsBefore, JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().ToArrayAsync()));
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
        Assert.Equal("ProcessStarted", Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync()).Kind);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task PositionActivationChecksNewPeopleAndKeepsItsScopePerContext(bool conflicting)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        seed.Position.Status = "Inactive";
        if (conflicting) db.Add(new SoDRule { Code = "SOD", Name = "General y contextual incompatibles",
            TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id, BusinessApplicationId = seed.Permissions[0].BusinessApplicationId,
            FirstTechnicalPermissionId = seed.Permissions[1].Id, SecondTechnicalPermissionId = seed.Permissions[2].Id,
            IncompatibilityType = "MutuallyExclusivePermissions", Status = "Active" });
        await db.SaveChangesAsync(); var task = await ProposeAsync(db, seed, status: "Active");
        await AssignAsync(db, seed, 0); await AssignAsync(db, seed, 1, otherPair: true);
        async Task<IReadOnlyList<long>> Apply(CancellationToken ct)
        {
            var people = await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct);
            await AssertProgressAsync(fixture, task.Id); return people;
        }
        if (conflicting)
        {
            var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => new SoDActivationGuard(db).ExecuteAsync(task.Id, Apply));
            Assert.Equal("SOD_ACTIVATION_CONFLICT", error.ErrorCode); db.ChangeTracker.Clear();
            Assert.Equal("Inactive", (await db.Positions.SingleAsync()).Status);
            Assert.Equal(seed.Roles[0].Id, (await db.PositionLaborRoles.SingleAsync()).LaborRoleId);
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
            Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        }
        else
        {
            await new SoDActivationGuard(db).ExecuteAsync(task.Id, Apply);
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!;
            Assert.Equal(new[] { seed.People[0].Id, seed.People[1].Id }.Order(), PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PersonIds);
            Assert.Equal(new[] { seed.Permissions[1].Id, seed.Permissions[2].Id }.Order(), checkpoint.PersonScopes[seed.People[0].Id].GrantTechnicalPermissionIds!.Order());
            Assert.Equal(new[] { seed.Permissions[1].Id, seed.Permissions[3].Id }.Order(), checkpoint.PersonScopes[seed.People[1].Id].GrantTechnicalPermissionIds!.Order());
            Assert.Equal("ProcessStarted", Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync()).Kind);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionDescriptiveEditPreservesInactiveLinksAndHasNoAccessChildren()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var link = await db.PositionLaborRoles.SingleAsync(); link.Status = "Inactive"; await db.SaveChangesAsync();
        var beforeVersion = link.RowVersion.ToArray(); var before = (await Models(db).GetAsync(seed.Position.PublicId))!;
        await Models(db).SaveAsync(seed.Position.PublicId, PutPositionLaborRoleModelRequest.From(before).ToSaveRequest() with { Name = "Sólo el nombre", Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        Assert.Empty(await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id)); db.ChangeTracker.Clear();
        link = await db.PositionLaborRoles.SingleAsync(); Assert.Equal("Inactive", link.Status); Assert.Equal(beforeVersion, link.RowVersion);
        Assert.Empty(PolicyAccessReconciliationCheckpoint.Read((await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson)!.PersonScopes);
    }

    [LiveSqlServerTheory, InlineData("Job"), InlineData("Identity"), InlineData("DryRun"), InlineData("Version"), InlineData("Composition"), Trait("Category", "LiveConnector")]
    public async Task PositionRejectsChangedAuthorityBeforeApplying(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var task = await ProposeAsync(db, seed);
        var payload = JsonNode.Parse(task.PayloadJson)!.AsObject();
        if (change == "Job") task.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        if (change == "Identity") payload["entityId"] = seed.Position.Id + 1;
        if (change == "DryRun") payload["dryRun"] = true;
        if (change == "Version") (await db.Positions.SingleAsync()).Description = "Edición concurrente";
        if (change == "Composition") db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Roles[1].Id, TechnicalPermissionId = seed.Permissions[4].Id });
        task.PayloadJson = payload.ToJsonString(); await db.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(seed.Roles[0].Id, (await db.PositionLaborRoles.SingleAsync()).LaborRoleId);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task PositionCreationProtectsItsReservedVersionAndDoesNotReapply(bool concurrent)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var created = await Models(db).SaveAsync(null, new("NUEVA", "Alta", "", "Medium", "Active", [], null, null));
        Assert.Equal("Pending", created.Status); var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        if (concurrent)
        {
            await using var other = fixture.CreateContext(); (await other.Positions.SingleAsync()).Description = "Borrador modificado"; await other.SaveChangesAsync();
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
            Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        }
        else
        {
            await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
            var version = (await db.Positions.AsNoTracking().SingleAsync()).RowVersion;
            await Models(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
            Assert.Equal(version, (await db.Positions.AsNoTracking().SingleAsync()).RowVersion);
            Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
            await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(task.Id, "worker-posicion", new(true));
            Assert.Equal("ProcessResult", Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync()).Kind);
        }
    }

    private static PositionLaborRoleModelService Models(SataxisDbContext db, ICurrentSysUserService? actor = null, IAuditWriter? audit = null)
        => new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, actor ?? PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db), null!);
    private static async Task<ExecutionQueueItem> ProposeAsync(SataxisDbContext db, Seed seed, ICurrentSysUserService? actor = null, string? status = null)
    {
        var models = Models(db, actor); var before = (await models.GetAsync(seed.Position.PublicId))!;
        await models.SaveAsync(seed.Position.PublicId, PutPositionLaborRoleModelRequest.From(before).ToSaveRequest() with
        { Name = "Cambio completo", LaborRoleIds = [seed.Roles[1].PublicId], Status = status ?? before.Status, Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task); return task;
    }
    private static async Task RunAsync(SataxisDbContext db, ExecutionQueueItem task)
    {
        task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = "worker-posicion";
        task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
    }
    private static async Task AssertProgressAsync(PartialUpdateSqlFixture fixture, long taskId)
    {
        await using var db = fixture.CreateContext(); db.Database.SetCommandTimeout(5); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var queue = new ExecutionQueueService(db); await queue.HeartbeatByInternalIdAsync(taskId, "worker-posicion", TimeSpan.FromMinutes(10), timeout.Token);
        Assert.NotNull(await queue.UpdateOwnedProgressByInternalIdAsync(taskId, "worker-posicion", TimeSpan.FromMinutes(10), new(53, 0, 2, "Transacción de prueba abierta", "posicion-v1"), timeout.Token));
    }
    private static async Task AssignAsync(SataxisDbContext db, Seed seed, int index, bool otherPair = false)
    {
        db.Add(new PersonOrganizationalAssignment { PersonId = seed.People[index].Id, OrganizationUnitPositionId = seed.Pairs[otherPair ? 1 : 0].Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = seed.People[index].Id, LaborRoleId = seed.Roles[4].Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
    }
    private static async Task<Seed> SeedAsync(SataxisDbContext db)
    {
        var position = new Position { Code = "POS", Name = "Posición" }; var type = new OrganizationUnitType { Code = "TIPO", Name = "Tipo" };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" }; var app = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        var roles = Enumerable.Range(0, 5).Select(x => new LaborRole { Code = "ROL" + x, Name = "Rol " + x }).ToArray();
        var people = Enumerable.Range(0, 3).Select(x => new Person { EmployeeNumber = "PERSONA" + x, FirstName = "Persona", LastName = x.ToString(), EmploymentStatus = "Active" }).ToArray();
        db.AddRange(position, type, platform, app, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); db.AddRange(roles); db.AddRange(people); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", Type = TechnicalConnectionTypes.ActiveDirectoryLdap, TechnicalPlatformId = platform.Id };
        var units = Enumerable.Range(0, 2).Select(x => new OrganizationUnit { Code = "UNI" + x, Name = "Unidad " + x, OrganizationUnitTypeId = type.Id }).ToArray();
        db.Add(connection); db.AddRange(units); await db.SaveChangesAsync();
        var pairs = units.Select(unit => new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id }).ToArray();
        var connector = new Connector { Code = "CONECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Add(connector); db.AddRange(pairs); await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource { Code = "RECURSO", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "FICTICIO", ExternalReferenceType = "SamAccountName", BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id };
        db.AddRange(resource, new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id }); await db.SaveChangesAsync();
        var permissions = Enumerable.Range(0, 5).Select(x => new TechnicalPermission { Code = "PERM" + x, Name = "Permiso " + x,
            BusinessApplicationId = app.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" }).ToArray();
        db.AddRange(permissions); await db.SaveChangesAsync();
        for (var index = 0; index < 5; index++) db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[index].Id, TechnicalPermissionId = permissions[index].Id });
        db.AddRange(new PositionLaborRole { PositionId = position.Id, LaborRoleId = roles[0].Id },
            new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pairs[0].Id, LaborRoleId = roles[2].Id },
            new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pairs[1].Id, LaborRoleId = roles[3].Id });
        await db.SaveChangesAsync(); return new(position, roles, permissions, people, pairs);
    }
    private sealed record Seed(Position Position, LaborRole[] Roles, TechnicalPermission[] Permissions, Person[] People, OrganizationUnitPosition[] Pairs);
    private static ActionGovernancePolicy Policy(string entity, string operation, SysUser approver) => new() { Code = entity + operation, Name = "Aprobar " + operation,
        EntityType = entity, OperationType = operation, ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active,
        RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] };
    private static async Task<(SysUser Requester, SysUser Approver)> ActorsAsync(SataxisDbContext db)
    {
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid" };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(requester, approver, role); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync(); return (requester, approver);
    }
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de Posición"; public string CorrelationId => "posicion"; public string RequestPath => "/api/positions"; public string HttpMethod => "PATCH";
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null,
            string? category = null, string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de prueba.");
    }
}
