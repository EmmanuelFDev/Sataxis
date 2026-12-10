using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationCompositionApprovesTheDestinationOfAnIncludedLogicalRole()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        var initial = Request(connectorId);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var definitions = GovernedDefinitions(db, requester);
        var created = await definitions.SaveAsync(null, initial);
        var creationTask = await db.ExecutionQueueItems.SingleAsync();
        await ApplyDefinitionAsync(db, requester, creationTask);
        db.ChangeTracker.Clear();
        var appliedCreation = await db.ExecutionQueueItems.SingleAsync(x => x.Id == creationTask.Id);
        appliedCreation.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var application = await db.BusinessApplications.SingleAsync(x => x.PublicId == created.Application.PublicId);
        var parent = await db.TechnicalRoles.SingleAsync(x => x.Code == "RAIZ");
        var permission = await db.TechnicalPermissions.SingleAsync();
        var container = new TechnicalRole { Code = "CONTENEDOR", Name = "Contenedor lógico" };
        var owner = new Person { EmployeeNumber = "188-COMPOSICION", FirstName = "Ana", LastName = "Funcional" };
        db.AddRange(container, owner); await db.SaveChangesAsync();
        db.Add(new TechnicalRolePermission { TechnicalRoleId = container.Id, TechnicalPermissionId = permission.Id });
        application.FunctionalOwnerPersonId = owner.Id;
        (await db.SysUsers.SingleAsync(x => x.Id == approver.Id)).PersonId = owner.Id;
        const string operation = ExecutionOperationTypes.ChangeTechnicalComposition;
        var policy = ApplicationPolicy(nameof(TechnicalRole), operation, approver);
        policy.Flows = [new(Guid.NewGuid(), "Composición", [operation],
            [new() { SourceId = "Targets.ApplicationFunctional", Label = "Responsable funcional" }])];
        db.Add(policy);
        await db.SaveChangesAsync();
        var role = initial.Roles.Single(x => x.Definition!.Code == "RAIZ").Definition!;
        var edit = initial with
        {
            Application = initial.Application with { ConnectorIds = null, FunctionalOwnerPersonId = owner.PublicId },
            RowVersion = Convert.ToBase64String(application.RowVersion),
            Permissions = [],
            Roles = [new(parent.PublicId, parent.PublicId, "Save", role with
            {
                BusinessApplicationId = application.PublicId, Resource = null,
                TechnicalAccessResourceId = (await Models(db).GetTechnicalRoleAsync(parent.PublicId))!.TechnicalAccessResourceId,
                RoleRelations = [new(container.PublicId)]
            }, Convert.ToBase64String(parent.RowVersion))]
        };

        var preview = await definitions.PreviewApprovalsAsync(application.PublicId, edit, requester.PublicId, default);
        var flow = Assert.Single(preview.Flows);
        Assert.Null(flow.Issue);
        Assert.Equal(approver.Username, Assert.Single(flow.Assignees).Username);
        Assert.Single(await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(BusinessApplication)).ToArrayAsync());

        await definitions.SaveAsync(application.PublicId, edit);
        var pending = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(BusinessApplication) && x.Status == ExecutionQueueStatuses.Paused);
        var frozen = await db.ApprovalWorkflows.AsNoTracking().SingleAsync(x => x.SourceId == pending.PublicId);
        Assert.Null(frozen.Resolution!.BlockReason);
        Assert.Equal(approver.PublicId, Assert.Single(frozen.Resolution.Obligations).UserId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationTechnicalDraftsResolveResponsibilitiesFromReservedChildDestinations()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var person = new Person { EmployeeNumber = "188-CONECTOR", FirstName = "Ana", LastName = "Técnica" };
        db.Add(person);
        await db.SaveChangesAsync();
        approver.PersonId = person.Id;
        var connector = await db.Connectors.SingleAsync(x => x.PublicId == connectorId);
        connector.TechnicalOwnerPersonId = person.Id;
        foreach (var entity in new[] { nameof(TechnicalRole), nameof(TechnicalPermission) })
        {
            var policy = ApplicationPolicy(entity, ExecutionOperationTypes.Create, approver);
            policy.Flows = [new(Guid.NewGuid(), "Alta técnica", [ExecutionOperationTypes.Create],
                [new() { SourceId = "Targets.ConnectorTechnical", Label = "Responsable técnico del Conector" }])];
            db.Add(policy);
        }
        await db.SaveChangesAsync();

        var result = await GovernedDefinitions(db, requester).SaveAsync(null, Request(connectorId));
        Assert.True(result.Application.CreationPending);
        Assert.Empty(await db.TechnicalPermissions.ToArrayAsync());
        Assert.Empty(await db.TechnicalRoles.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        Assert.All(flows, flow =>
        {
            Assert.Null(flow.Resolution!.BlockReason);
            Assert.Equal(approver.PublicId, Assert.Single(flow.Resolution.Obligations).UserId);
        });
        var service = new AccessChangeTaskApplicationService(db, new ApplicationActor(approver));
        var detail = (await service.GetByIdAsync(task.PublicId))!;
        Assert.DoesNotContain("approvalTargetScopes", detail.PayloadJson);
        foreach (var flow in flows)
        {
            var obligation = Assert.Single(flow.Resolution!.Obligations);
            var response = await service.ApproveAsync(task.PublicId, new("Revisado", flow.PublicId, 1,
                obligation.Id, flow.ReportCycleId, Convert.ToBase64String(flow.RowVersion)));
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        }
        await ApplyDefinitionAsync(db, requester, task);
        Assert.Single(await db.TechnicalPermissions.ToArrayAsync());
        Assert.Equal(2, await db.TechnicalRoles.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompleteDefinitionWaitsForEveryPolicyAndAppliesApplicationLinksPermissionsAndRolesAtomically()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        foreach (var (entity, operation) in new[] { (nameof(BusinessApplication), "Create"), (nameof(BusinessApplication), "UpdateConnectors"),
                     (nameof(TechnicalPermission), "Create"), (nameof(TechnicalRole), "Create") }) db.Add(ApplicationPolicy(entity, operation, approver));
        await db.SaveChangesAsync();
        var service = GovernedDefinitions(db, requester);
        var result = await service.SaveAsync(null, Request(connector));
        var id = result.Application.PublicId;
        Assert.True(result.Application.CreationPending); Assert.Equal("Inactive", result.Application.Status); Assert.Equal(1, result.PendingChanges);
        Assert.Empty(await db.BusinessApplicationConnectors.ToArrayAsync());
        Assert.Empty(await db.TechnicalRoles.ToArrayAsync()); Assert.Empty(await db.TechnicalPermissions.ToArrayAsync());
        Assert.Empty(await db.TechnicalAccessResources.ToArrayAsync());
        var catalog = new TechnicalAccessCatalogService(db);
        Assert.Empty(await catalog.GetScopesAsync());
        var connectorInternalId = await db.Connectors.Where(x => x.PublicId == connector).Select(x => x.Id).SingleAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.ValidateScopeByInternalIdsAsync(result.Application.Id, connectorInternalId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new EnterpriseLookupService(db).GetByPublicIdsAsync("applications", [id]));
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(3, flows.Length);
        Assert.Equal(3, await db.UserNotifications.CountAsync(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.Kind == "ApprovalPending"));
        foreach (var flow in flows)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver))
                .ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
            if (flow != flows.Last())
            {
                var management = Management(db, requester);
                task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                await management.PrepareModelPopulationAsync(task.Id);
                await Assert.ThrowsAsync<InvalidOperationException>(() => management.ApplyDefinitionModelAsync(task.Id));
                db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
                task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
                Assert.Empty(await db.TechnicalRoles.ToArrayAsync()); Assert.Empty(await db.BusinessApplicationConnectors.ToArrayAsync());
            }
        }
        await ApplyDefinitionAsync(db, requester, task);
        db.ChangeTracker.Clear();
        var applied = await db.BusinessApplications.SingleAsync(x => x.PublicId == id);
        Assert.False(applied.CreationPending); Assert.Equal("Active", applied.Status);
        Assert.Single(await db.BusinessApplicationConnectors.ToArrayAsync()); Assert.Single(await db.TechnicalPermissions.ToArrayAsync());
        Assert.Equal(2, await db.TechnicalRoles.CountAsync()); Assert.Single(await db.TechnicalRolePermissions.ToArrayAsync());
        Assert.Single(await db.TechnicalRoleCompositions.ToArrayAsync()); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(3, await db.ApprovalWorkflowDecisions.CountAsync());
        var version = applied.RowVersion.ToArray();
        await Management(db, requester).ApplyDefinitionModelAsync(task.Id);
        Assert.Equal(version, (await db.BusinessApplications.AsNoTracking().SingleAsync()).RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryApplicationAttributeIncludingProcessesWaitsForItsPolicy()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var app = new BusinessApplication { Code = "APP", Name = "Original", Description = "Conservar" };
        var process = new BusinessProcess { Code = "PROCESO", Name = "Proceso" };
        var owner1 = new Person { EmployeeNumber = "FUNC", FirstName = "Funcional", LastName = "Prueba" };
        var owner2 = new Person { EmployeeNumber = "TEC", FirstName = "Técnico", LastName = "Prueba" };
        db.AddRange(app, process, owner1, owner2, ApplicationPolicy(nameof(BusinessApplication), "UpdateAttributes", approver)); await db.SaveChangesAsync();
        var management = Management(db, requester);
        var names = new[] { "code", "name", "description", "criticality", "functionalOwnerPersonId", "technicalOwnerPersonId", "certificationFrequency", "businessProcessIds" };
        for (var field = 0; field < names.Length; field++)
        {
            db.ChangeTracker.Clear();
            var before = (await management.GetAsync(app.PublicId))!;
            Assert.Null((await management.UpdateAsync(app.PublicId, PutBusinessApplicationRequest.From(before)))!.ModelChangeTaskId);
            var node = JsonSerializer.SerializeToNode(PutBusinessApplicationRequest.From(before), Json)!.AsObject();
            node["operationReason"] = "Actualizar el atributo de la Aplicación con aprobación.";
            node[names[field]] = field == 4 ? JsonValue.Create(owner1.PublicId) : field == 5 ? JsonValue.Create(owner2.PublicId)
                : field == 7 ? new JsonArray(JsonValue.Create(process.PublicId)) : JsonValue.Create(new[] { "NUEVO", "Nombre aprobado", "Descripción aprobada", "High", "", "", "Annual" }[field]);
            var saved = (await management.UpdateAsync(app.PublicId, node.Deserialize<PutBusinessApplicationRequest>(Json)!))!;
            Assert.Equal(before.RowVersion, saved.RowVersion); Assert.Equal(before.Name, saved.Name);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
            Assert.Single(await db.UserNotifications.Where(x => x.RecipientSysUserId == approver.Id
                && x.Occurrence.SourceId == task.PublicId && x.Occurrence.Kind == "ApprovalPending").ToArrayAsync());
            var modelDetail = (await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver)).GetByIdAsync(task.PublicId))!;
            var review = Assert.Single(modelDetail.ChangeContext!.Changes);
            Assert.Equal(new[] { "Código", "Nombre", "Descripción", "Criticidad", "Responsable funcional", "Responsable técnico", "Frecuencia de certificación", "Procesos de Negocio" }[field], review.Field);
            Assert.NotEqual(review.Before, review.After);
            var occurrence = await db.NotificationOccurrences.SingleAsync(x => x.SourceId == task.PublicId && x.Kind == "ApprovalPending");
            var notificationContext = (await NotificationContextQuery.ForOccurrenceAsync(db, occurrence, default))!;
            var expectedChanges = JsonSerializer.SerializeToNode(modelDetail.ChangeContext.Changes, Json);
            Assert.True(JsonNode.DeepEquals(expectedChanges, JsonSerializer.SerializeToNode(notificationContext.Changes, Json)));
            var jobDetail = (await new ExecutionQueueService(db).GetAsync(task.PublicId))!;
            Assert.True(JsonNode.DeepEquals(expectedChanges, JsonSerializer.SerializeToNode(jobDetail.ChangeContext!.Changes, Json)));
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver)).ApproveAsync(task.PublicId, new("Revisado"))).Status);
            await ApplyDefinitionAsync(db, requester, task);
            var effective = (await management.GetAsync(app.PublicId))!;
            Assert.Equal(JsonSerializer.Serialize(node.Deserialize<PutBusinessApplicationRequest>(Json)!.ToSaveRequest() with { OperationReason = null }, Json),
                JsonSerializer.Serialize(PutBusinessApplicationRequest.From(effective).ToSaveRequest(), Json));
            Assert.Contains(await db.AuditLogs.Where(x => x.TargetEntityPublicId == app.PublicId).ToArrayAsync(),
                audit => audit.Justification == node["operationReason"]!.GetValue<string>());
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
        Assert.Single(await db.BusinessApplicationBusinessProcesses.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MixedApplicationAttributesAndStatusHaveIndependentFlowsWithoutPartialWrites()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var app = new BusinessApplication { Code = "APP", Name = "Original" };
        db.AddRange(app, ApplicationPolicy(nameof(BusinessApplication), "UpdateAttributes", approver), ApplicationPolicy(nameof(BusinessApplication), "Deactivate", approver));
        await db.SaveChangesAsync();
        var management = Management(db, requester);
        var before = (await management.GetAsync(app.PublicId))!;
        var node = JsonSerializer.SerializeToNode(PutBusinessApplicationRequest.From(before), Json)!.AsObject(); node["name"] = "Mixto"; node["status"] = "Inactive";
        node["operationReason"] = "Modificar los atributos y desactivar la Aplicación.";
        var saved = (await management.UpdateAsync(app.PublicId, node.Deserialize<PutBusinessApplicationRequest>(Json)!))!;
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
        var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, flows.Length);
        Assert.Equal(2, await db.UserNotifications.CountAsync(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.Kind == "ApprovalPending"));
        await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver)).ApproveAsync(task.PublicId, new("Primera", flows[0].PublicId));
        Assert.Equal("Original", (await management.GetAsync(app.PublicId))!.Name); Assert.Equal("Active", (await management.GetAsync(app.PublicId))!.Status);
        await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver)).ApproveAsync(task.PublicId, new("Segunda", flows[1].PublicId));
        await ApplyDefinitionAsync(db, requester, task);
        Assert.Equal("Mixto", (await management.GetAsync(app.PublicId))!.Name); Assert.Equal("Inactive", (await management.GetAsync(app.PublicId))!.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationDefinitionKeepsWorkerHeartbeatAndProgressAvailableBeforeBusinessCommit()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync(); var connector = await SeedConnectorAsync(fixture);
        SysUser requester; long id; const string worker = "Worker de definiciones";
        await using (var setup = fixture.CreateContext())
        {
            requester = (await ActorsAsync(setup)).Requester;
            var prepared = await GovernedDefinitions(setup, requester).SaveAsync(null, Request(connector));
            var task = await setup.ExecutionQueueItems.SingleAsync(); id = task.Id;
            task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await setup.SaveChangesAsync(); await Management(setup, requester).PrepareModelPopulationAsync(id);
        }
        await using var db = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await new SoDActivationGuard(db).ExecuteAsync(id, token => Management(db, requester).ApplyDefinitionModelAsync(id, token), ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(id, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(id, worker, TimeSpan.FromMinutes(10), new(80, 1, 1, "Definición aplicada"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    private static async Task ApplyDefinitionAsync(SataxisDbContext db, SysUser requester, ExecutionQueueItem task)
    {
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var actor = new SATAxis.Worker.WorkerCurrentSysUserService();
        var management = new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, actor), new AccessImpactPopulationQuery(db));
        await management.PrepareModelPopulationAsync(task.Id);
        await new SoDActivationGuard(db).ExecuteAsync(task.Id, ct => management.ApplyDefinitionModelAsync(task.Id, ct));
    }
    private static BusinessApplicationManagementService Management(SataxisDbContext db, SysUser requester, IAuditWriter? audit = null) => new(db,
        audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, new ApplicationActor(requester)), new AccessImpactPopulationQuery(db));
    private static BusinessApplicationDefinitionService GovernedDefinitions(SataxisDbContext db, SysUser requester)
    {
        var tasks = new AccessChangeTaskApplicationService(db, new ApplicationActor(requester)); var audit = PartialUpdateSqlFixture.Audit(db); var population = new AccessImpactPopulationQuery(db);
        return new(db, Management(db, requester), new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), audit, tasks, population), new TechnicalCatalogLifecycleService(db, audit, tasks, population));
    }
    private static ActionGovernancePolicy ApplicationPolicy(string entity, string operation, SysUser approver) => new()
    {
        Code = entity + operation, Name = "Aprobar " + operation, EntityType = entity, OperationType = operation, ExecutionMode = ActionExecutionModes.Governed,
        Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }]
    };
    private static async Task<(SysUser Requester, SysUser Approver)> ActorsAsync(SataxisDbContext db)
    {
        db.ActionGovernancePolicies.RemoveRange(await db.ActionGovernancePolicies.Where(x => x.ExecutionMode == ActionExecutionModes.Immediate).ToArrayAsync());
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        db.AddRange(role, requester, approver, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        return (requester, approver);
    }
    private sealed class ApplicationActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada de Aplicación";
        public string CorrelationId => "definicion-aplicacion";
        public string RequestPath => "/api/applications";
        public string HttpMethod => "PUT";
    }
}
