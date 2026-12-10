using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Batch;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Guid MechanismId = Guid.NewGuid();

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AppliedDefinitionKeepsCapturedReasonInBothApplicationAudits()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture); await StartAsync(fixture);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var baseRequest = Request(connector);
        var request = baseRequest with
        {
            Application = baseRequest.Application with { ConnectorIds = [] },
            Permissions = [], Roles = [], Reason = "Alta inmediata indicada por una persona"
        };
        Assert.Equal(HttpStatusCode.OK, await SendAsync(fixture, null, request));
        await using var check = fixture.CreateContext();
        var proposal = await check.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(BusinessApplication));
        Assert.Empty(await check.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        await ApplyAsync(fixture, proposal.Id);
        var notice194 = Assert.Single(await check.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal(nameof(BusinessApplication), notice194.ResourceType);
        Assert.DoesNotContain(request.Reason!, notice194.Summary);
        foreach (var action in new[] { "RequestBusinessApplicationDefinition", "BusinessApplicationCreated" })
        {
            var audit = await check.AuditLogs.SingleAsync(x => x.Action == action);
            Assert.Equal(request.Reason, audit.Justification);
            using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
            Assert.NotEqual("Absent", context.RootElement.GetProperty("origin").GetString());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedCreateKeepsNewAccessesInertAndResolvesDraftReferences()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture); await StartAsync(fixture);
        var request = Request(connector);
        Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(fixture, null, request));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.True(HttpStatusCode.OK == await SendAsync(fixture, null, request), fixture.LastResponseBody);
        await using var check = fixture.CreateContext();
        var app = await check.BusinessApplications.SingleAsync();
        Assert.True(app.CreationPending); Assert.Equal("Inactive", app.Status);
        Assert.Empty(await check.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Empty(await check.BusinessApplicationConnectors.ToArrayAsync());
        Assert.Empty(await check.TechnicalRoles.ToArrayAsync()); Assert.Empty(await check.TechnicalPermissions.ToArrayAsync());
        Assert.Empty(await check.TechnicalAccessResources.ToArrayAsync());
        var task = await check.ExecutionQueueItems.SingleAsync();
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal("BusinessApplicationModel", payload.RootElement.GetProperty("operationVariant").GetString());
        var after = ChangeReferenceNames.Parse(payload.RootElement.GetProperty("afterJson").GetString());
        var definition = after.GetProperty("definition");
        foreach (var draft in definition.GetProperty("permissions").EnumerateArray()
            .Concat(definition.GetProperty("roles").EnumerateArray()))
            Assert.Equal(app.PublicId, draft.GetProperty("definition").GetProperty("businessApplicationId").GetGuid());
        var names = ChangeReferenceNames.Read(task.ChangeReferenceNamesJson);
        Assert.Equal(app.Name, names.Find<BusinessApplication>(app.Id)?.Name);
        var changes = ModelChangeReviewProjection.Read(names, default, after);
        Assert.Contains(changes, x => x.Field == "Permiso Técnico Permiso · Aplicación"
            && x.IsNewValue && x.After.Contains(app.Name));
        Assert.Contains(changes, x => x.Field == "Rol Técnico Rol hijo · Permisos Técnicos" && x.After == "Permiso");
        Assert.Contains(changes, x => x.Field == "Rol Técnico Rol raíz · Roles contribuyentes" && x.After.Contains("Rol hijo"));
        Assert.Contains(changes, x => x.Field == "Permiso Técnico Permiso · Operaciones"
            && x.After.Contains("Reversión") && x.After.Contains("Heredar del Conector"));
        await ApplyAsync(fixture, task.Id);
        await using var applied = fixture.CreateContext();
        var nestedAudits = await applied.AuditLogs.Where(x => x.Action == "CreateTechnicalRoleModel" || x.Action == "CreateTechnicalPermissionModel").ToArrayAsync();
        Assert.Equal(3, nestedAudits.Length);
        nestedAudits = [.. nestedAudits, await applied.AuditLogs.SingleAsync(x => x.Action == "BusinessApplicationCreated")];
        Assert.All(nestedAudits, audit =>
        {
            Assert.Equal(request.Reason, audit.Justification);
            using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
            Assert.Equal(task.PublicId.ToString(), context.RootElement.GetProperty("originTaskId").GetString());
        });
        Assert.False((await applied.BusinessApplications.SingleAsync()).CreationPending);
        Assert.All(await applied.TechnicalRoles.ToArrayAsync(), x => Assert.Equal("Active", x.Status));
        Assert.Single(await applied.TechnicalRolePermissions.ToArrayAsync()); Assert.Single(await applied.TechnicalRoleCompositions.ToArrayAsync());
        var child = await applied.TechnicalRoles.SingleAsync(x => x.Code == "HIJO");
        var model = (await Models(applied).GetTechnicalRoleAsync(child.PublicId))!;
        Assert.Equal("PlatformEntitlement", model.MaterializationMode); Assert.Equal("SqlCustomCommand", model.Action);
        Assert.Equal("ROL_HIJO", model.Resource!.ExternalReference); Assert.Equal("VENTAS", model.Resource.ExternalScope);
        Assert.True(model.Resource.Shared); Assert.Equal(5, model.Operations!.Count);
        var notice194 = Assert.Single(await applied.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal(nameof(BusinessApplication), notice194.ResourceType);
        Assert.Equal(app.PublicId, notice194.ResourceId);
        Assert.DoesNotContain(request.Reason!, notice194.Summary);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InvalidDraftsAndRoleCyclesAreRejectedWithoutPersistingAnyChange()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture); await StartAsync(fixture); fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var request = Request(connector);
        var invalid = new[] {
            request with { Roles = [null!] },
            request with { Reason = new string('x', 4001) },
            request with { Roles = [request.Roles[0] with { Key = request.Permissions[0].Key }] },
            request with { Roles = [request.Roles[0], request.Roles[1] with {
                Definition = request.Roles[1].Definition! with { RoleRelations = [new(request.Roles[0].Key)] } }] },
        };
        foreach (var value in invalid)
        {
            Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(fixture, null, value));
            await using var check = fixture.CreateContext();
            Assert.Empty(await check.BusinessApplications.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.TechnicalAccessResources.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.AuditLogs.ToListAsync());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LateFailureRollsBackApplicationLinksResourcesProposalsAndAudit()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture); await StartAsync(fixture); fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var request = Request(connector);
        var invalid = request with { Roles = [request.Roles[0], request.Roles[1] with {
            Definition = request.Roles[1].Definition! with { TechnicalPermissionIds = [Guid.NewGuid()] } }] };
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(fixture, null, invalid));
        await using (var check = fixture.CreateContext())
        {
            Assert.Empty(await check.BusinessApplications.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.BusinessApplicationConnectors.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.TechnicalRoles.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.TechnicalPermissions.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.TechnicalAccessResources.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await check.AuditLogs.ToListAsync());
        }
        Assert.Equal(HttpStatusCode.OK, await SendAsync(fixture, null, request));
        await using var retry = fixture.CreateContext();
        Assert.Single(await retry.BusinessApplications.ToListAsync());
        Assert.Single(await retry.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedEditRejectsStaleOrForeignAccessAndPreservesEffectiveModel()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture); await StartAsync(fixture); fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var create = Request(connector);
        Assert.Equal(HttpStatusCode.OK, await SendAsync(fixture, null, create));
        Guid appId, permissionId;
        await using (var setup = fixture.CreateContext())
        {
            appId = (await setup.BusinessApplications.SingleAsync()).PublicId;
            foreach (var taskId in await setup.ExecutionQueueItems.OrderBy(item => item.Id).Select(item => item.Id).ToArrayAsync())
                await ApplyAsync(fixture, taskId);
            await using var fresh = fixture.CreateContext();
            permissionId = (await fresh.TechnicalPermissions.SingleAsync()).PublicId;
        }
        await using var db = fixture.CreateContext();
        var app = await db.BusinessApplications.AsNoTracking().SingleAsync();
        var model = (await Models(db).GetTechnicalPermissionAsync(permissionId))!;
        var definition = create.Permissions.Single().Definition! with { BusinessApplicationId = appId,
            TechnicalAccessResourceId = model.TechnicalAccessResourceId, Resource = null, Description = "Descripción propuesta" };
        var edit = new SaveBusinessApplicationDefinitionRequest(create.Application with { Name = "Aplicación editada", ConnectorIds = null },
            Convert.ToBase64String(app.RowVersion), [new(permissionId, permissionId, "Save", definition, model.RowVersion)], [], "Edición conjunta");
        // PUT no acepta el contrato de alta ni un perfil incompleto o sin versión.
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put,
            $"/api/applications/{appId}/definition", JsonSerializer.Serialize(edit, Json)));
        var body = JsonSerializer.SerializeToNode(EditRequest(edit), Json)!.AsObject();
        foreach (var field in new[] { "criticality", "rowVersion", "functionalOwnerPersonId", "permissions" })
        {
            var incomplete = body.DeepClone().AsObject(); incomplete.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put,
                $"/api/applications/{appId}/definition", incomplete.ToJsonString()));
        }
        var invalidVersion = body.DeepClone().AsObject(); invalidVersion["rowVersion"] = "AQID";
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put,
            $"/api/applications/{appId}/definition", invalidVersion.ToJsonString()));
        var processId = Guid.NewGuid();
        foreach (var processes in new[] { new[] { Guid.Empty }, new[] { processId, processId } })
        {
            var invalidProcesses = body.DeepClone().AsObject();
            invalidProcesses["businessProcessIds"] = JsonSerializer.SerializeToNode(processes, Json);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put,
                $"/api/applications/{appId}/definition", invalidProcesses.ToJsonString()));
        }
        Assert.Equal(HttpStatusCode.Conflict, await SendAsync(fixture, appId, edit with { Permissions = [edit.Permissions[0] with { RowVersion = "AAAAAAAAAAA=" }] }));
        var other = new BusinessApplication { Code = "OTRA", Name = "Otra Aplicación" }; db.Add(other); await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(fixture, other.PublicId, edit with { RowVersion = Convert.ToBase64String(other.RowVersion) }));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(fixture, appId, edit));
        await using var check = fixture.CreateContext();
        Assert.Equal("Aplicación", (await check.BusinessApplications.SingleAsync(item => item.PublicId == appId)).Name);
        Assert.NotEqual("Descripción propuesta", (await check.TechnicalPermissions.SingleAsync()).Description);
        Assert.Equal(2, await check.ExecutionQueueItems.CountAsync());
        Assert.Single(await check.BusinessApplicationConnectors.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedEditCreatesPermissionBeforeDependentRoleAndAppliesTheirRelation()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture); var create = Request(connector);
        Guid appId; string version; long[] initialTasks;
        await using (var setup = fixture.CreateContext())
        {
            var result = await Definitions(setup).SaveAsync(null, create with { Permissions = [], Roles = [], Reason = null });
            appId = result.Application.PublicId;
            initialTasks = await setup.ExecutionQueueItems.Select(x => x.Id).ToArrayAsync();
            foreach (var initialTask in initialTasks)
                await ApplyAsync(fixture, initialTask);
            version = Convert.ToBase64String(await setup.BusinessApplications.AsNoTracking().Where(x => x.PublicId == appId)
                .Select(x => x.RowVersion).SingleAsync());
        }
        var request = create with { Application = create.Application with { ConnectorIds = null }, RowVersion = version, Roles = [create.Roles[1]] };
        long id;
        await using (var prepare = fixture.CreateContext())
        {
            await Definitions(prepare).SaveAsync(appId, request);
            id = (await prepare.ExecutionQueueItems.SingleAsync(x => !initialTasks.Contains(x.Id))).Id;
            Assert.Empty(await prepare.TechnicalRoles.ToArrayAsync()); Assert.Empty(await prepare.TechnicalPermissions.ToArrayAsync());
        }
        await ApplyAsync(fixture, id);
        await using var applied = fixture.CreateContext();
        var permission = await applied.TechnicalPermissions.SingleAsync(); var role = await applied.TechnicalRoles.SingleAsync();
        Assert.Equal("Active", role.Status); Assert.Equal("Active", permission.Status);
        var relation = await applied.TechnicalRolePermissions.SingleAsync();
        Assert.Equal(role.Id, relation.TechnicalRoleId); Assert.Equal(permission.Id, relation.TechnicalPermissionId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentCombinedEditsPersistOneCompleteVersionWithoutPartialProposals()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync(); var connector = await SeedConnectorAsync(fixture);
        Guid appId; string version;
        await using (var setup = fixture.CreateContext())
        {
            var initial = await Definitions(setup).SaveAsync(null, Request(connector) with { Permissions = [], Roles = [], Reason = null });
            appId = initial.Application.PublicId;
            var creation = await setup.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(BusinessApplication));
            await ApplyAsync(fixture, creation.Id);
            version = Convert.ToBase64String(await setup.BusinessApplications.AsNoTracking().Where(x => x.PublicId == appId)
                .Select(x => x.RowVersion).SingleAsync());
        }
        async Task<bool> Save(string name)
        {
            await using var context = fixture.CreateContext();
            try { await Definitions(context).SaveAsync(appId, Request(connector) with { Application = Request(connector).Application with { Name = name, ConnectorIds = null },
                RowVersion = version, Roles = [] }); return true; }
            catch (ResourceVersionConflictException) { return false; }
        }
        var results = await Task.WhenAll(Save("Primera edición"), Save("Segunda edición")); Assert.Equal(1, results.Count(x => x));
        long taskId;
        await using (var check = fixture.CreateContext())
        {
            Assert.Equal("Aplicación", (await check.BusinessApplications.SingleAsync()).Name);
            Assert.Empty(await check.TechnicalPermissions.ToArrayAsync());
            taskId = (await check.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(BusinessApplication)
                && x.FinishedAt == null)).Id;
        }
        await ApplyAsync(fixture, taskId);
        await using var final = fixture.CreateContext();
        Assert.Contains((await final.BusinessApplications.SingleAsync()).Name, new[] { "Primera edición", "Segunda edición" });
        Assert.Single(await final.TechnicalPermissions.ToArrayAsync());
    }

    private static PartialUpdateSqlFixture Fixture() => new() { ApplyPublicIdentifierResponseFilter = true,
        ConfigureServices = services => services.AddScoped<IBusinessApplicationDefinitionService>(provider =>
            Definitions(provider.GetRequiredService<SataxisDbContext>())) };
    private static BusinessApplicationDefinitionService Definitions(SataxisDbContext db)
    {
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit);
        var population = new AccessImpactPopulationQuery(db);
        return new(db, new BusinessApplicationManagementService(db, audit, tasks, population),
            new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), audit, tasks, population),
            new TechnicalCatalogLifecycleService(db, audit, tasks, population));
    }
    private static TechnicalAccessModelService Models(SataxisDbContext db) => new(db, new TechnicalAccessCatalogService(db),
        PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db));
    private static async Task ApplyAsync(PartialUpdateSqlFixture fixture, long id)
    {
        await using var db = fixture.CreateContext();
        var task = await db.ExecutionQueueItems.SingleAsync(item => item.Id == id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (task.EntityType == nameof(BusinessApplication))
        {
            var management = new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db));
            await management.PrepareModelPopulationAsync(id);
            await new SoDActivationGuard(db).ExecuteAsync(id, ct => management.ApplyDefinitionModelAsync(id, ct));
        }
        else await Models(db).ApplyProposedModelByInternalTaskIdAsync(id);
        db.ChangeTracker.Clear();
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(id, new(true));
    }
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersistenceConcurrencyBecomesConflictAndRollsBackTheWholeDraft()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        await StartAsync(fixture, new PermissionSaveConflict()); fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.Conflict, await SendAsync(fixture, null, Request(connector)));
        using var response = JsonDocument.Parse(fixture.LastResponseBody);
        Assert.Contains("La definición cambió", response.RootElement.GetProperty("message").GetString());
        await using var check = fixture.CreateContext();
        Assert.Empty(await check.BusinessApplications.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await check.BusinessApplicationConnectors.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await check.TechnicalAccessResources.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await check.TechnicalPermissions.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await check.TechnicalRoles.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await check.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await check.AuditLogs.ToListAsync());
    }

    private static async Task StartAsync(PartialUpdateSqlFixture fixture, params IInterceptor[] interceptors) => await fixture.StartAsync(provider => {
        var db = provider.GetRequiredService<SataxisDbContext>();
        return new BusinessApplicationsController(null!, null!, new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db)), null!,
            new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db)));
    }, interceptors);
    private static Task<HttpStatusCode> SendAsync(PartialUpdateSqlFixture fixture, Guid? id, SaveBusinessApplicationDefinitionRequest request)
        => fixture.SendAsync(id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            id.HasValue ? $"/api/applications/{id}/definition" : "/api/applications/definition",
            id.HasValue ? JsonSerializer.Serialize(EditRequest(request), Json) : JsonSerializer.Serialize(request, Json));

    private static PutBusinessApplicationDefinitionRequest EditRequest(SaveBusinessApplicationDefinitionRequest request) => new()
    {
        Code = request.Application.Code, Name = request.Application.Name, Description = request.Application.Description!,
        Criticality = request.Application.Criticality!, Status = request.Application.Status!,
        CertificationFrequency = request.Application.CertificationFrequency!,
        FunctionalOwnerPersonId = request.Application.FunctionalOwnerPersonId,
        TechnicalOwnerPersonId = request.Application.TechnicalOwnerPersonId,
        BusinessProcessIds = request.Application.BusinessProcessIds!.ToArray(),
        RowVersion = Convert.FromBase64String(request.RowVersion!), ConnectorIds = request.Application.ConnectorIds,
        Permissions = request.Permissions, Roles = request.Roles, OperationReason = request.Reason,
        OriginalConnectorIds = request.OriginalConnectorIds
    };

    private sealed class PermissionSaveConflict : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<TechnicalPermission>().Any(entry => entry.State == EntityState.Added))
                throw new DbUpdateConcurrencyException("Conflicto de escritura provocado por la prueba.");
            return ValueTask.FromResult(result);
        }
    }

    private static SaveBusinessApplicationDefinitionRequest Request(Guid connector)
    {
        var permission = Guid.NewGuid(); var child = Guid.NewGuid(); var root = Guid.NewGuid();
        var definition = new SaveTechnicalPermissionModelRequest("PERMISO", "Permiso", Guid.Empty, connector, null,
            new() { Code = "", ResourceType = "Object", ExternalReference = "ACCESO", ExternalReferenceType = "SqlCustomCommand", ExternalScope = null, ResourcePath = null },
            "SqlCustomCommand", "", "Medium", "Active",
            Operations: new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type =>
            new TechnicalPermissionOperationModel(null, type, "InheritConnector", null, null, null, null, "Active")).ToArray()) { AccessMechanismId = MechanismId };
        var childRole = new SaveTechnicalRoleModelRequest("HIJO", "Rol hijo", Guid.Empty, connector, "", "Medium", "Active",
            [permission], MaterializationMode: "PlatformEntitlement", DefaultTargetScope: "RoleOnly",
            Resource: new() { Code = "", ResourceType = "Object", ExternalReference = "ROL_HIJO",
                ExternalReferenceType = "SqlCustomCommand", ExternalScope = "VENTAS", ResourcePath = null },
            Operations: new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type =>
                new TechnicalRoleOperationModel(null, type, "Inherited", null, null, null, null, null, null, "Active")).ToArray())
            { Action = "SqlCustomCommand", AccessMechanismId = MechanismId };
        var rootRole = new SaveTechnicalRoleModelRequest("RAIZ", "Rol raíz", Guid.Empty, connector, "", "Medium", "Active", [],
            MaterializationMode: "PlatformEntitlement", DefaultTargetScope: "RoleOnly", RoleRelations: [new(child)],
            Resource: new() { Code = "", ResourceType = "Object", ExternalReference = "ROL_RAIZ",
                ExternalReferenceType = "SqlCustomCommand", ExternalScope = "VENTAS", ResourcePath = null },
            Operations: new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type =>
                new TechnicalRoleOperationModel(null, type, "Inherited", null, null, null, null, null, null, "Active")).ToArray())
            { Action = "SqlCustomCommand", AccessMechanismId = MechanismId };
        return new(new("APP", "Aplicación", "", "Medium", null, null, "Active", "OnDemand", [], [connector]), null,
            [new(permission, null, "Save", definition, null)], [new(root, null, "Save", rootRole, null), new(child, null, "Save", childRole, null)], "Prueba de borrador");
    }
    private static async Task<Guid> SeedConnectorAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        await ApplicationModelSqlTestPolicies.UseImmediateAsync(db);
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" }; db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = MechanismId, Name = "Consultas de prueba", Kind = "SqlCustomCommand",
            Operations = new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type => new ConnectorAccessMechanismOperation {
                OperationType = type, ExecutionMode = "Automatic", CommandTemplate = "SELECT CAST(1 AS int), @ResourceExternalScope AS ExternalScope" }).ToArray() };
        var connector = new Connector { Code = "SQL", Name = "SQL", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "Custom", mechanisms = new[] { mechanism } }, Json) };
        db.Add(connector); await db.SaveChangesAsync(); return connector.PublicId;
    }
}
