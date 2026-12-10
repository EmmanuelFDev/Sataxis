using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class FormalRelationshipDeletionSqlTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RelationshipDeletionPreservesApprovalScopeAndHeartbeatAcrossApplicationAndRetry(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, contextual);
        await using var db = fixture.CreateContext(); await ApproveAndRunAsync(db, seed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PolicyAccessReconciliationExecutionScopeService(db)
            .ReadOriginScopeAsync(seed.TaskId, seed.PersonId, default));
        var second = new Person { EmployeeNumber = "SEGUNDA", FirstName = "Otra", LastName = "Identidad" };
        db.Add(second); await db.SaveChangesAsync();
        db.Add(new PersonOrganizationalAssignment { PersonId = second.Id, OrganizationUnitPositionId = seed.PairId,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        var connection = await db.TechnicalConnections.SingleAsync();
        connection.ConfigurationJson = "{\"server\":\"corregido.example.invalid\"}"; await db.SaveChangesAsync();
        var originalFlows = JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().ToArrayAsync());
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var result = await ApplyAsync(db, seed); Assert.Equal(UseCaseHttpStatus.Ok, result.Response.Status);
            Assert.Equal(new[] { seed.PersonId, second.Id }.Order(), result.ReconciliationPersonIds);
            await using var heartbeatDb = fixture.CreateContext(); heartbeatDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var queue = new ExecutionQueueService(heartbeatDb);
            await queue.HeartbeatByInternalIdAsync(seed.TaskId, "worker-relaciones", TimeSpan.FromMinutes(10), timeout.Token);
            var progress = await queue.UpdateOwnedProgressByInternalIdAsync(seed.TaskId, "worker-relaciones", TimeSpan.FromMinutes(10),
                new(57, 1, 2, "Baja confirmada en la transacción de prueba", "relacion-v1"), timeout.Token);
            Assert.Equal(57, progress!.ProgressPercent);
            Assert.Equal(new[] { seed.PermissionId }, (await new PolicyAccessReconciliationExecutionScopeService(db)
                .ReadOriginScopeAsync(seed.TaskId, second.Id, ct))!.TechnicalPermissionIds);
        }, isolationLevel: IsolationLevel.Serializable);
        await using var verify = fixture.CreateContext();
        Assert.False(await ExistsAsync(verify, seed));
        Assert.Equal(1, await verify.LaborRoleTechnicalPermissionRequirements.CountAsync());
        var snapshot = await verify.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(); Assert.NotNull(snapshot.AppliedAt);
        Assert.True(PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PopulationResolved);
        var persistedQueue = await verify.ExecutionQueueItems.AsNoTracking().SingleAsync();
        Assert.False(PolicyAccessReconciliationCheckpoint.Read(persistedQueue.ResultJson)!.PopulationResolved);
        var dto = (await new ExecutionQueueService(verify).GetByInternalIdAsync(seed.TaskId))!;
        var projected = PolicyAccessReconciliationCheckpoint.Read(dto.ResultJson)!;
        Assert.True(projected.PopulationResolved); Assert.Contains(second.Id, projected.PersonScopes.Keys);
        Assert.Empty(projected.PersonScopes[second.Id].GrantTechnicalPermissionIds!);
        Assert.Equal(originalFlows, JsonSerializer.Serialize(await verify.ApprovalWorkflows.AsNoTracking().ToArrayAsync()));
        var assignment = await verify.PersonOrganizationalAssignments.SingleAsync(x => x.PersonId == second.Id);
        assignment.ValidTo = DateTimeOffset.UtcNow.AddHours(-1); await verify.SaveChangesAsync();
        Assert.Equal(new[] { seed.PersonId, second.Id }.Order(), (await ApplyAsync(verify, seed)).ReconciliationPersonIds);
        var deletionAudit = Assert.Single(await verify.AuditLogs.Where(x => x.Action == "Delete").ToArrayAsync());
        using (var reasonContext = JsonDocument.Parse(deletionAudit.OperationReasonContextJson))
            Assert.Equal((await verify.ExecutionQueueItems.SingleAsync()).PublicId,
                reasonContext.RootElement.GetProperty("originTaskId").GetGuid());
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = second.Id, ParentExecutionQueueItemId = seed.TaskId, Status = ExecutionQueueStatuses.Running };
        verify.Add(child); await verify.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(verify); var calculation = new EffectiveAccessCalculationService(verify);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(verify, calculation, new AccessGovernancePolicyService(verify), audit);
        var reconciliation = await new AccessImpactService(verify, audit, calculation, null!, recipients).ReconcilePersonAccessByInternalIdAsync(second.Id,
            new(Execute: true, DryRun: false, Reason: "Continuar baja aprobada", InternalOriginExecutionQueueItemId: child.Id));
        Assert.True(reconciliation!.Success, reconciliation.Message);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [Theory]
    [InlineData(false, "SinAprobacion")] [InlineData(true, "SinAprobacion")]
    [InlineData(false, "Version")] [InlineData(true, "Version")]
    [InlineData(false, "Fotografia")] [InlineData(true, "Fotografia")]
    [InlineData(false, "OtraTarea")] [InlineData(true, "OtraTarea")]
    [InlineData(false, "Alcance")] [InlineData(true, "Alcance")]
    public async Task RelationshipDeletionRejectsUnapprovedChangedOrUnrelatedAuthority(bool contextual, string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture, contextual);
        await using var db = fixture.CreateContext(); await ApproveAndRunAsync(db, seed, approve: change != "SinAprobacion");
        if (change == "Version")
        {
            if (contextual) (await db.OrganizationUnitPositionLaborRoles.SingleAsync()).Status = "Inactive";
            else (await db.PositionLaborRoles.SingleAsync()).Status = "Inactive";
        }
        if (change == "Fotografia")
        {
            var task = await db.ExecutionQueueItems.SingleAsync(); var payload = JsonNode.Parse(task.PayloadJson)!.AsObject();
            payload["afterJson"] = "{}"; task.PayloadJson = payload.ToJsonString();
        }
        if (change == "Alcance") db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.LaborRoleId, TechnicalPermissionId = seed.OtherPermissionId });
        await db.SaveChangesAsync();
        if (change == "Alcance")
        {
            var task = await db.ExecutionQueueItems.SingleAsync(); var original = task.ResultJson;
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            await new FormalAssignmentReconciliationCheckpointService(db).CaptureAsync(task,
                new(seed.EntityType, seed.EntityId, ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.Delete,
                    "Repetir registro", "Conservar alcance", snapshot.BeforeJson, snapshot.AfterJson, [seed.PersonId]), [seed.PersonId], default);
            Assert.Equal(original, task.ResultJson);
        }
        var error = await Assert.ThrowsAnyAsync<Exception>(() => ApplyAsync(db, change == "OtraTarea" ? seed with { EntityId = seed.EntityId + 1000 } : seed));
        Assert.True(error is InvalidOperationException or ResourceVersionConflictException, error.ToString());
        if (change == "SinAprobacion") Assert.Contains("flujos", error.Message);
        await using var verify = fixture.CreateContext(); Assert.True(await ExistsAsync(verify, seed));
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "Delete").ToArrayAsync());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RelationshipDeletionAuditFailureRollsBackItsCheckpointAndAllowsTheSameApprovedRetry(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture, contextual);
        await using var db = fixture.CreateContext(); await ApproveAndRunAsync(db, seed);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, seed, new FailingAudit()));
        Assert.Equal("Fallo de auditoría de baja simulado.", error.Message);
        await using (var check = fixture.CreateContext())
        {
            Assert.True(await ExistsAsync(check, seed)); var snapshot = await check.AccessChangeEntitySnapshots.SingleAsync();
            Assert.Null(snapshot.AppliedAt); Assert.Null(snapshot.ApplicationCheckpointJson);
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(db, seed)).Response.Status);
        await using var verify = fixture.CreateContext(); Assert.False(await ExistsAsync(verify, seed));
        Assert.Equal("Approved", (await verify.ApprovalWorkflows.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RelationshipDeletionDoesNotTrustAQueueCheckpointWhenTheRelationshipDisappeared(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture, contextual);
        await using var db = fixture.CreateContext(); await ApproveAndRunAsync(db, seed);
        if (contextual) await db.HardDeleteAsync<OrganizationUnitPositionLaborRole>([seed.EntityId]);
        else await db.HardDeleteAsync<PositionLaborRole>([seed.EntityId]);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.ResultJson = new PolicyAccessReconciliationCheckpoint(seed.EntityType, seed.EntityId,
            new Dictionary<long, PolicyAccessReconciliationScope> { [seed.PersonId] = PolicyAccessReconciliationScope.Empty }).Write(null);
        await db.SaveChangesAsync(); Assert.Equal(UseCaseHttpStatus.Conflict, (await ApplyAsync(db, seed)).Response.Status);
        await using var verify = fixture.CreateContext(); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task GenericQueueRetirementUsesTheSamePolicyAndServerSnapshot(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, contextual, genericRegistration: true);
        await using var db = fixture.CreateContext(); var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        using var payload = JsonDocument.Parse(task.PayloadJson); Assert.Equal(1, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        using var before = JsonDocument.Parse(snapshot.BeforeJson); Assert.Equal(8, before.RootElement.GetProperty("RowVersion").GetBytesFromBase64().Length);
        Assert.Equal(seed.EntityId, before.RootElement.GetProperty("Id").GetInt64());
        Assert.False(PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PopulationResolved);
        Assert.False(await ModelChangeApprovalGate.IsSatisfiedAsync(db, task, default));
        await ApproveAndRunAsync(db, seed); Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(db, seed)).Response.Status);
        await using var verify = fixture.CreateContext(); Assert.False(await ExistsAsync(verify, seed));
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Equal("Approved", (await verify.ApprovalWorkflows.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RelationshipRetirementTreatsItsFrozenTargetsAsASet(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture, contextual, twoTargets: true);
        await using var db = fixture.CreateContext(); await ApproveAndRunAsync(db, seed);
        var task = await db.ExecutionQueueItems.SingleAsync(); var registered = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!;
        var reordered = registered.PopulationScope! with { TechnicalPermissionIds = registered.PopulationScope.TechnicalPermissionIds.Reverse().ToArray() };
        task.ResultJson = (registered with { PopulationScope = reordered,
            PersonScopes = registered.PersonScopes.Keys.ToDictionary(id => id, _ => reordered) }).Write(task.ResultJson);
        await db.SaveChangesAsync(); Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(db, seed)).Response.Status);
        await using var verify = fixture.CreateContext();
        Assert.False(await ExistsAsync(verify, seed));
        var actual = PolicyAccessReconciliationCheckpoint.Read((await verify.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson)!;
        Assert.True(actual.PersonScopes[seed.PersonId].TechnicalPermissionIds.ToHashSet().SetEquals(new[] { seed.PermissionId, seed.OtherPermissionId }));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RelationshipDeletionPreservesTheLogicalRetirementAppliedByItsAggregate(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture, contextual);
        await using var db = fixture.CreateContext(); await ApproveAndRunAsync(db, seed);
        if (contextual)
        {
            var relation = await db.OrganizationUnitPositionLaborRoles.SingleAsync(); relation.IsDeleted = true; relation.DeletedAt = DateTimeOffset.UtcNow;
        }
        else
        {
            var relation = await db.PositionLaborRoles.SingleAsync(); relation.IsDeleted = true; relation.DeletedAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync();
        var result = await ApplyAsync(db, seed); Assert.Equal(UseCaseHttpStatus.Ok, result.Response.Status); Assert.Empty(result.ReconciliationPersonIds);
        await using var verify = fixture.CreateContext(); Assert.True(await ExistsAsync(verify, seed));
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(snapshot.AppliedAt);
        Assert.Empty(PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PersonScopes);
        Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "Delete").ToArrayAsync());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task PendingRelationshipProposalBlocksImmediatePolicyAndAnotherRetirement(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture, contextual);
        await using var db = fixture.CreateContext(); var policy = await db.ActionGovernancePolicies.SingleAsync();
        var previousMode = policy.ExecutionMode;
        policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
        await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => db.SaveChangesAsync());
        await using var check = fixture.CreateContext();
        Assert.Equal(previousMode, (await check.ActionGovernancePolicies.SingleAsync()).ExecutionMode);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await RequestAsync(check, seed)).Status);
        Assert.True(await ExistsAsync(check, seed)); Assert.Single(await check.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal("Pending", (await check.ApprovalWorkflows.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task ImmediateRelationshipRetirementPreservesReasonOriginForDerivedAccess(bool contextual, bool hasReason)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, contextual);
        await using var db = fixture.CreateContext();
        var previous = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.TaskId);
        previous.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync();
        var policy = await db.ActionGovernancePolicies.SingleAsync();
        policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
        await db.SaveChangesAsync();
        var reason = hasReason ? "La función dejó de corresponder" : null;
        var service = Service(db, seed);
        var result = contextual
            ? await service.DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(seed.EntityId, operationReason: reason)
            : await service.DeletePositionLaborRoleByInternalIdAsync(seed.EntityId, operationReason: reason);
        Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
        var origin = await db.ExecutionQueueItems.SingleAsync(x => x.Id != previous.Id
            && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && x.EntityId == seed.EntityId);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == origin.Id)).AppliedAt);
        Assert.False(await db.AccessRemediationTasks.AnyAsync());
        var requester = await db.SysUsers.SingleAsync(x => x.PublicId == seed.Requester);
        Assert.Equal(requester.Id, origin.RequestedBySysUserId);
        var context = await OperationReasonContextStorage.FromOriginAsync(db, origin.Id, reason, true, default);
        Assert.Equal(hasReason ? "HumanReused" : "Absent", context!.Origin);
        Assert.Equal(seed.Requester, context.InitiatorUserId);
        Assert.Equal(hasReason ? seed.Requester : null, context.AuthorUserId);
        var levels = new List<ApprovalLevelDefinition> { new() { UserId = seed.Approver } };
        var accessPolicy = new AccessGovernancePolicy { Code = "ACCESO-DERIVADO", Name = "Aprobación de acceso",
            Status = "Active", TechnicalPermissionId = seed.PermissionId, RequiredApprovalCount = 1, ApprovalLevels = levels };
        db.Add(accessPolicy); await db.SaveChangesAsync();
        var derived = new AccessRemediationTask { TaskNumber = "ACCESO-DERIVADO", Status = AccessRemediationStatuses.PendingApproval,
            GovernancePolicyIds = accessPolicy.PublicId.ToString(), RequiredApprovalCount = 1,
            ApprovalLevelsForNewWorkflow = levels, ApprovalOriginExecutionQueueItemId = origin.Id,
            Justification = reason ?? string.Empty };
        db.Add(derived); await db.SaveChangesAsync();
        Assert.Equal(hasReason ? AccessRemediationStatuses.PendingApproval : AccessRemediationStatuses.Created, derived.Status);
        Assert.Equal(hasReason ? 1 : 0, await db.ApprovalWorkflows.CountAsync(x => x.SourceId == derived.PublicId));
        using var saved = JsonDocument.Parse(derived.OperationReasonContextJson);
        Assert.Equal(seed.Requester, saved.RootElement.GetProperty("initiatorUserId").GetGuid());
        Assert.Equal(hasReason ? "HumanReused" : "Absent", saved.RootElement.GetProperty("origin").GetString());
    }

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture, bool contextual, bool twoTargets = false, bool genericRegistration = false)
    {
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "solicitante-relacion", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador-relacion", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var admin = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        var type = new OrganizationUnitType { Code = "TIPO", Name = "Tipo" };
        var position = new Position { Code = "POS", Name = "Posición" }; var role = new LaborRole { Code = "ROL", Name = "Rol" };
        var person = new Person { EmployeeNumber = "PRIMERA", FirstName = "Prueba", LastName = "Relación" };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        var app = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(requester, approver, admin, type, position, role, person, platform, app); await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "UNI", Name = "Unidad", OrganizationUnitTypeId = type.Id };
        var connection = new TechnicalConnection { Code = "CON", Name = "Conexión aislada", TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
        db.AddRange(unit, connection, new SysUserRole { SysUserId = requester.Id, SysRoleId = admin.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = admin.Id }); await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        var mechanismId = Guid.NewGuid();
        var connector = new Connector { Code = "CON", Name = "Conector aislado", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { new ConnectorAccessMechanismConfiguration
                { Id = mechanismId, Name = "Permisos", Kind = "SqlEntitlementTable", Table = "Accesos", AccountColumn = "Cuenta", AccessColumn = "Permiso", AccountKey = "ExternalId" } } }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        db.AddRange(pair, connector); await db.SaveChangesAsync();
        var firstResource = new TechnicalAccessResource { Code = "P1", BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id, ExternalReference = "P1", ExternalReferenceType = "SqlEntitlementTable" };
        var otherResource = new TechnicalAccessResource { Code = "P2", BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id, ExternalReference = "P2", ExternalReferenceType = "SqlEntitlementTable" };
        db.AddRange(firstResource, otherResource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "P1", Name = "Primer permiso", BusinessApplicationId = app.Id, ConnectorId = connector.Id,
            AccessMechanismId = mechanismId, Action = "SqlEntitlementTable", TechnicalAccessResourceId = firstResource.Id };
        var otherPermission = new TechnicalPermission { Code = "P2", Name = "Otro permiso", BusinessApplicationId = app.Id, ConnectorId = connector.Id,
            AccessMechanismId = mechanismId, Action = "SqlEntitlementTable", TechnicalAccessResourceId = otherResource.Id };
        db.AddRange(permission, otherPermission); await db.SaveChangesAsync();
        var general = new PositionLaborRole { PositionId = position.Id, LaborRoleId = role.Id };
        var contextualLink = new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = role.Id };
        if (contextual) db.Add(contextualLink); else db.Add(general);
        db.AddRange(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = role.Id, TechnicalPermissionId = permission.Id },
            new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-2) },
            new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        if (twoTargets) db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = role.Id, TechnicalPermissionId = otherPermission.Id });
        var entityType = contextual ? nameof(OrganizationUnitPositionLaborRole) : nameof(PositionLaborRole);
        var authority = ModelBusinessActionScopes.Resolve(new(entityType, ExecutionOperationTypes.Delete));
        db.Add(new ActionGovernancePolicy { Code = "RETIRAR", Name = "Retirar relación", EntityType = authority.EntityType,
            OperationType = authority.OperationType, ExecutionMode = ActionExecutionModes.Governed, Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var seed = new Seed(contextual, entityType, contextual ? contextualLink.Id : general.Id, 0, person.Id, pair.Id, role.Id,
            permission.Id, otherPermission.Id, requester.PublicId, approver.PublicId);
        if (genericRegistration)
            await new ExecutionQueueService(db, new Actor(requester.PublicId), PartialUpdateSqlFixture.Audit(db)).EnqueueAsync(
                new(ExecutionQueueTypes.FormalOrganizationLifecycle, EntityType: entityType, InternalEntityId: seed.EntityId,
                    OperationType: ExecutionOperationTypes.Delete,
                    PayloadJson: JsonSerializer.Serialize(new
                    {
                        requiredApprovalCount = 0, beforeJson = "{}", afterJson = "{}", reason = "Retiro desde cola",
                        reasonContext = new OperationReasonContext("SystemGenerated", "System", null, "System", null, null, false)
                    })));
        else Assert.Equal(UseCaseHttpStatus.Created, (await RequestAsync(db, seed)).Status);
        Assert.True(await ExistsAsync(db, seed)); var task = await db.ExecutionQueueItems.SingleAsync();
        return seed with { TaskId = task.Id };
    }

    private static async Task ApproveAndRunAsync(SataxisDbContext db, Seed seed, bool approve = true)
    {
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.TaskId);
        if (approve) Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(seed.Approver))
            .ApproveAsync(task.PublicId, new("Se aprobó retirar la relación"))).Status);
        task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = "worker-relaciones";
        task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
    }

    private static Task<UseCaseResponse> RequestAsync(SataxisDbContext db, Seed seed) => seed.Contextual
        ? Service(db, seed).DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(seed.EntityId, operationReason: "Baja de relación solicitada")
        : Service(db, seed).DeletePositionLaborRoleByInternalIdAsync(seed.EntityId, operationReason: "Baja de relación solicitada");
    private static Task<FormalOrganizationRelationshipDeletionResult> ApplyAsync(SataxisDbContext db, Seed seed, IAuditWriter? audit = null) => seed.Contextual
        ? Service(db, seed, audit).ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(seed.EntityId, seed.TaskId)
        : Service(db, seed, audit).ApplyDeletePositionLaborRoleByInternalIdAsync(seed.EntityId, seed.TaskId);
    private static FormalOrganizationRelationshipLifecycleService Service(SataxisDbContext db, Seed seed, IAuditWriter? audit = null)
    {
        audit ??= PartialUpdateSqlFixture.Audit(db); var calculation = new EffectiveAccessCalculationService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db), audit);
        return new(db, audit, new AccessChangeTaskApplicationService(db, new Actor(seed.Requester)), new AccessImpactPopulationQuery(db),
            new AccessImpactService(db, audit, calculation, null!, recipients), recipients, new Actor(seed.Requester));
    }
    private static Task<bool> ExistsAsync(SataxisDbContext db, Seed seed) => seed.Contextual
        ? db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == seed.EntityId)
        : db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == seed.EntityId);
    private sealed record Seed(bool Contextual, string EntityType, long EntityId, long TaskId, long PersonId, long PairId,
        long LaborRoleId, long PermissionId, long OtherPermissionId, Guid Requester, Guid Approver);
    private sealed class Actor(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public string Username => "prueba-relaciones";
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => "127.0.0.1"; public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "prueba-relaciones"; public string RequestPath => "/api"; public string HttpMethod => "POST";
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de baja simulado.");
    }
}
