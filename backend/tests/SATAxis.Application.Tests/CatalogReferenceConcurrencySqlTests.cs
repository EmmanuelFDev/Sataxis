using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CatalogReferenceConcurrencySqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CostCenterKeepsCompanyValidUntilCommit() => VerifyCompanyAsync<CostCenter, PutCostCenterRequest, CostCentersController>(
        new() { Code = "CC", Name = "Original", Status = "Active" }, "costcenters", (db, tasks) =>
        {
            var boundary = new RelationshipPublicBoundaryService(db);
            var audit = PartialUpdateSqlFixture.Audit(db);
            var lifecycle = new FormalOrganizationLifecycleService(db, audit, boundary, tasks);
            return new(new CrudService<CostCenter>(db, audit), null!, lifecycle, boundary,
                new CostCenterApplicationService(db, boundary, lifecycle, audit, tasks));
        });

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitTypeKeepsCompanyValidUntilCommit() => VerifyCompanyAsync<OrganizationUnitType, PutOrganizationUnitTypeRequest, OrganizationUnitTypesController>(
        new() { Code = "TIPO", Name = "Original", Status = "Active" }, "organizationunittypes",
        (db, tasks) => new(new CrudService<OrganizationUnitType>(db, PartialUpdateSqlFixture.Audit(db)), null!, null!, new RelationshipPublicBoundaryService(db),
            new OrganizationUnitTypeModelService(db, new CrudService<OrganizationUnitType>(db, PartialUpdateSqlFixture.Audit(db)),
                new RelationshipPublicBoundaryService(db), tasks, PartialUpdateSqlFixture.Audit(db))));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task BusinessProcessKeepsCompanyValidUntilCommit() => VerifyCompanyAsync<BusinessProcess, PutBusinessProcessRequest, BusinessProcessesController>(
        new() { Code = "PROCESO", Name = "Original", Status = "Active" }, "businessprocesses",
        (db, tasks) => new(new CrudService<BusinessProcess>(db, PartialUpdateSqlFixture.Audit(db)), null!, null!, new RelationshipPublicBoundaryService(db), null!, new BusinessProcessModelService(db, new CrudService<BusinessProcess>(db, PartialUpdateSqlFixture.Audit(db)), new RelationshipPublicBoundaryService(db), tasks, PartialUpdateSqlFixture.Audit(db))));

    private static async Task VerifyCompanyAsync<TEntity, TPut, TController>(TEntity entity, string resource,
        Func<SataxisDbContext, IAccessChangeTaskApplicationService, TController> controller)
        where TEntity : PublicEntity where TPut : PutRequest where TController : class
    {
        await using var fixture = DirectCatalogFixture();
        await fixture.InitializeAsync();
        var company = new Company { Code = "EMP", Name = "Empresa referenciada" };
        await SeedAsync(fixture, company, entity);
        if (entity is OrganizationUnitType or BusinessProcess or CostCenter)
        {
            await using var setup = fixture.CreateContext();
            setup.Add(new ActionGovernancePolicy { Code = "TIPO_INMEDIATO", Name = "Edición inmediata de prueba",
                EntityType = typeof(TEntity).Name, OperationType = ExecutionOperationTypes.UpdateAttributes,
                ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
            await setup.SaveChangesAsync();
        }
        var probe = new BeforeSaveProbe<TEntity>(() => ChangeReferenceAsync<Company>(fixture, company.Id, "IsDeleted", true));
        await fixture.StartAsync(provider => controller(provider.GetRequiredService<SataxisDbContext>(),
            provider.GetRequiredService<IAccessChangeTaskApplicationService>()), probe);
        await VerifyRoutesAsync<TPut>(fixture, entity, resource, new() { ["companyId"] = company.PublicId }, probe, direct: true);
        // Después del commit el bloqueo debe liberarse. Una referencia ya eliminada debe rechazarse sin guardar.
        Assert.True(await ChangeReferenceAsync<Company>(fixture, company.Id, "IsDeleted", true));
        await AssertRejectedWithoutWritesAsync(fixture, entity.PublicId, resource, new() { ["companyId"] = company.PublicId }, HttpStatusCode.NotFound);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PlatformKeepsEachOwnerValidUntilCommit()
    {
        await using var fixture = DirectCatalogFixture();
        await fixture.InitializeAsync();
        var owners = new[] { Person("TEC"), Person("FUN"), Person("SEG") };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Original", Status = "Active" };
        await SeedAsync(fixture, [.. owners, platform]);
        await using (var setup = fixture.CreateContext())
        {
            setup.Add(new ActionGovernancePolicy { Code = "PLATAFORMA_INMEDIATA", Name = "Edición inmediata de prueba",
                EntityType = nameof(TechnicalPlatform), OperationType = ExecutionOperationTypes.UpdateAttributes,
                ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
            await setup.SaveChangesAsync();
        }
        var probe = new BeforeSaveProbe<TechnicalPlatform>(owners.Select(owner => (Func<Task<bool>>)(() =>
            ChangeReferenceAsync<Person>(fixture, owner.Id, "IsDeleted", true))).ToArray());
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var tasks = provider.GetRequiredService<IAccessChangeTaskApplicationService>();
            return new TechnicalPlatformsController(new CrudService<TechnicalPlatform>(db, PartialUpdateSqlFixture.Audit(db)), null!,
                new AccessCatalogPublicBoundaryService(db), new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db), tasks, null!), new TechnicalPlatformModelService(db, new CrudService<TechnicalPlatform>(db, PartialUpdateSqlFixture.Audit(db)), new AccessCatalogPublicBoundaryService(db), tasks, PartialUpdateSqlFixture.Audit(db)));
        }, probe);
        var changes = new JsonObject { ["technicalOwnerPersonId"] = owners[0].PublicId, ["functionalOwnerPersonId"] = owners[1].PublicId, ["securityOwnerPersonId"] = owners[2].PublicId };
        await VerifyRoutesAsync<PutTechnicalPlatformRequest>(fixture, platform, "technicalplatforms", changes, probe, direct: true);
        Assert.True(await ChangeReferenceAsync<Person>(fixture, owners[0].Id, "IsDeleted", true));
        await AssertRejectedWithoutWritesAsync(fixture, platform.PublicId, "technicalplatforms", changes, HttpStatusCode.NotFound);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ApplicationKeepsProcessesAndOwnersValidUntilCommit(bool templateUsesName)
    {
        await using var fixture = DirectCatalogFixture();
        await fixture.InitializeAsync();
        var process = new BusinessProcess { Code = "PROC", Name = "Proceso", Status = "Active" };
        var technical = Person("TEC"); var functional = Person("FUN");
        var application = new BusinessApplication { Code = "APP", Name = "Original", Status = "Active" };
        await SeedAsync(fixture, process, technical, functional, application);
        await using (var policies = fixture.CreateContext())
        {
            await ApplicationModelSqlTestPolicies.UseImmediateAsync(policies);
            var platform = new TechnicalPlatform { Code = "PLT", Name = "Plataforma" };
            policies.Add(platform);
            await policies.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", TechnicalPlatformId = platform.Id,
                Type = TechnicalConnectionTypes.SqlServer };
            policies.Add(connection);
            await policies.SaveChangesAsync();
            var connector = new Connector { Code = "C1", Name = "Conector", TechnicalConnectionId = connection.Id };
            policies.Add(connector);
            await policies.SaveChangesAsync();
            policies.AddRange(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id },
                new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = "Grant",
                    ExecutionMode = "Automatic", CommandTemplate = templateUsesName ? "SELECT @ApplicationName" : "SELECT @AccountName" });
            await new ExecutionQueueService(policies).GetSettingsAsync();
            policies.SystemParameters.Add(new SystemParameter
                { Key = WorkerDispatchParameterKeys.AccessModelChange, Value = WorkerDispatchModes.AutomaticAfterApproval });
            (await policies.SystemParameters.SingleAsync(x => x.Key == "ExecutionQueueEnabledQueues")).Value = ExecutionQueueNames.IamAccess;
            await policies.SaveChangesAsync();
        }
        var probe = new BeforeSaveProbe<BusinessApplication>(
            () => ChangeReferenceAsync<BusinessProcess>(fixture, process.Id, "IsDeleted", true),
            () => ChangeReferenceAsync<Person>(fixture, technical.Id, "IsDeleted", true),
            () => ChangeReferenceAsync<Person>(fixture, functional.Id, "IsDeleted", true));
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var tasks = provider.GetRequiredService<IAccessChangeTaskApplicationService>();
            var population = new AccessImpactPopulationQuery(db);
            return new BusinessApplicationsController(null!, null!, new BusinessApplicationManagementService(db, audit, tasks, population), null!,
                new TechnicalCatalogLifecycleService(db, audit, tasks, population));
        }, probe);
        var changes = new JsonObject { ["businessProcessIds"] = new JsonArray(JsonValue.Create(process.PublicId)),
            ["technicalOwnerPersonId"] = technical.PublicId, ["functionalOwnerPersonId"] = functional.PublicId };
        await VerifyRoutesAsync<PutBusinessApplicationRequest>(fixture, application, "applications", changes, probe,
            direct: !templateUsesName, applyWorker: !templateUsesName ? null : async jobId =>
        {
            var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(probe).Options;
            await using var workerDb = new SataxisDbContext(options);
            const string worker = "prueba-referencia-aplicacion";
            var queue = new ExecutionQueueService(workerDb);
            var claim = await queue.ClaimNextAsync(worker, TimeSpan.FromMinutes(3));
            Assert.NotNull(claim);
            Assert.Equal(jobId, claim.PublicId);
            Assert.Equal(ExecutionQueueTypes.AccessModelReconciliation, claim.JobType);
            var management = new BusinessApplicationManagementService(workerDb, PartialUpdateSqlFixture.Audit(workerDb));
            await management.PrepareModelPopulationAsync(claim.Id);
            var result = await new SoDActivationGuard(workerDb).ExecuteAsync(claim.Id, ct => management.ApplyDefinitionModelAsync(claim.Id, ct));
            Assert.Empty(result.PersonIds);
            var completed = await queue.CompleteOwnedByInternalIdAsync(claim.Id, worker, new(true) { ExpectedAttempt = claim.Attempts });
            Assert.Equal(ExecutionQueueStatuses.Completed, completed?.Status);
        });
        Assert.True(await ChangeReferenceAsync<BusinessProcess>(fixture, process.Id, "IsDeleted", true));
        await AssertRejectedWithoutWritesAsync(fixture, application.PublicId, "applications", changes, HttpStatusCode.BadRequest);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CostCenterDeactivationProtectsTheAbsenceOfActivePeopleUntilCommit()
    {
        await using var fixture = DirectCatalogFixture();
        await fixture.InitializeAsync();
        var center = new CostCenter { Code = "CC", Name = "Centro", Status = "Active" };
        await SeedAsync(fixture, center);
        await using (var setup = fixture.CreateContext())
        {
            setup.Add(new ActionGovernancePolicy { Code = "CC_ESTADO", Name = "Estado inmediato de prueba", EntityType = nameof(CostCenter),
                OperationType = ExecutionOperationTypes.Deactivate, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
            await setup.SaveChangesAsync();
        }
        var probe = new BeforeSaveProbe<CostCenter>(async () =>
        {
            await using var concurrent = fixture.CreateContext();
            await concurrent.Database.OpenConnectionAsync();
            await concurrent.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 300");
            var person = Person("NUEVA"); person.CostCenterId = center.Id;
            concurrent.Add(person);
            try { await concurrent.SaveChangesAsync(); return true; }
            catch (Exception exception) when (exception.GetBaseException() is SqlException { Number: 1222 }) { return false; }
        });
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var boundary = new RelationshipPublicBoundaryService(db);
            var audit = PartialUpdateSqlFixture.Audit(db);
            var tasks = provider.GetRequiredService<IAccessChangeTaskApplicationService>();
            var lifecycle = new FormalOrganizationLifecycleService(db, audit, boundary, tasks);
            return new CostCentersController(new CrudService<CostCenter>(db, PartialUpdateSqlFixture.Audit(db)), null!,
                lifecycle, boundary, new CostCenterApplicationService(db, boundary, lifecycle, audit, tasks));
        }, probe);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        SetSubmissionKey(fixture, true);
        probe.Arm();
        var status = await fixture.SendAsync(HttpMethod.Patch, $"/api/costcenters/{center.PublicId}",
            new JsonObject { ["rowVersion"] = Convert.ToBase64String(center.RowVersion), ["operationReason"] = "Desactivar el Centro de Costo sin Personas activas.",
                ["changes"] = new JsonObject { ["status"] = "Inactive" } }.ToJsonString());
        Assert.True(status == HttpStatusCode.OK, fixture.LastResponseBody);
        Assert.True(probe.AllBlocked, "No debe aparecer una Persona activa entre la validación de dependencias y la desactivación.");
        await using var verify = fixture.CreateContext();
        Assert.Equal("Inactive", (await verify.CostCenters.SingleAsync()).Status);
        Assert.Empty(await verify.Persons.ToListAsync());
        var applied = await verify.ModelChangeRequests.SingleAsync(x => x.Status == ModelChangeRequestStatuses.Applied);
        Assert.Equal(new[] { "RequestCostCenterChange", "Update" }, await verify.AuditLogs
            .Where(x => x.TargetEntityPublicId == center.PublicId).OrderBy(x => x.Action).Select(x => x.Action).ToArrayAsync());
        Assert.Single(await verify.AuditLogs.Where(x => x.TargetEntityPublicId == applied.PublicId && x.Action == "ApplyModelChange").ToArrayAsync());
    }

    private static async Task VerifyRoutesAsync<TPut>(PartialUpdateSqlFixture fixture, PublicEntity entity, string resource,
        JsonObject referenceChanges, IProbe probe, bool direct = false, Func<Guid, Task>? applyWorker = null) where TPut : PutRequest
    {
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/{resource}/{entity.PublicId}";
        var fields = PartialUpdateContract<TPut>.EditablePropertyNames(Json);
        await using var initial = fixture.CreateContext();
        var auditCount = await initial.AuditLogs.CountAsync(x => x.TargetEntityPublicId == entity.PublicId);
        var proposals = 0;
        foreach (var method in new[] { HttpMethod.Patch, HttpMethod.Put, HttpMethod.Post })
        {
            var current = (await fixture.Client.GetFromJsonAsync<JsonObject>(route))!;
            var version = current["rowVersion"]!.GetValue<string>();
            var changes = referenceChanges.DeepClone().AsObject(); changes["name"] = "Edición " + method.Method;
            var request = new JsonObject { ["rowVersion"] = version, ["operationReason"] = "Verificar la integridad de la referencia al guardar" };
            if (method == HttpMethod.Patch) request["changes"] = changes;
            else
            {
                foreach (var field in fields)
                    request[field] = field == "personIds"
                        ? new JsonArray(current["persons"]!.AsArray().Select(person => JsonValue.Create(person!["id"]!.GetValue<Guid>())).ToArray())
                        : current[field]?.DeepClone();
                foreach (var field in changes) request[field.Key] = field.Value?.DeepClone();
            }
            probe.Arm();
            SetSubmissionKey(fixture, direct && method != HttpMethod.Post);
            var status = await fixture.SendAsync(method, method == HttpMethod.Post ? route + "/update" : route, request.ToJsonString());
            Assert.True(status == HttpStatusCode.OK, fixture.LastResponseBody);
            if (applyWorker is not null)
            {
                Assert.False(probe.AllBlocked);
                var accepted = JsonNode.Parse(fixture.LastResponseBody)!;
                Assert.Equal(version, accepted["rowVersion"]!.GetValue<string>());
                await applyWorker(accepted["modelChangeTaskId"]!.GetValue<Guid>());
            }
            Assert.True(probe.AllBlocked, $"{resource}/{method}: la referencia pudo cambiar entre validación y escritura.");
            var saved = (await fixture.Client.GetFromJsonAsync<JsonObject>(route))!;
            Assert.NotEqual(version, saved["rowVersion"]!.GetValue<string>());
            foreach (var change in changes) Assert.True(JsonNode.DeepEquals(change.Value, saved[change.Key]));
            await using var verify = fixture.CreateContext();
            auditCount += applyWorker is null ? 2 : 3;
            Assert.Equal(auditCount, await verify.AuditLogs.CountAsync(x => x.TargetEntityPublicId == entity.PublicId));
            if (direct)
            {
                Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
                Assert.Equal(++proposals, await verify.ModelChangeRequests.CountAsync(x => x.EntityType == entity.GetType().Name && x.EntityId == entity.Id
                    && x.Status == ModelChangeRequestStatuses.Applied && x.ExecutionQueueItemId == null));
            }
            else Assert.Empty(await verify.ModelChangeRequests.ToArrayAsync());
        }
    }

    private static async Task AssertRejectedWithoutWritesAsync(PartialUpdateSqlFixture fixture, Guid id, string resource, JsonObject changes, HttpStatusCode expected)
    {
        var route = $"/api/{resource}/{id}";
        var before = (await fixture.Client.GetFromJsonAsync<JsonObject>(route))!;
        await using var db = fixture.CreateContext();
        var auditCount = await db.AuditLogs.CountAsync();
        var body = new JsonObject { ["rowVersion"] = before["rowVersion"]!.DeepClone(), ["changes"] = changes.DeepClone(),
            ["operationReason"] = "Validar el rechazo de una referencia retirada" };
        body["changes"]!["name"] = "No guardar";
        if (resource is not "applications") SetSubmissionKey(fixture, true);
        Assert.Equal(expected, await fixture.SendAsync(HttpMethod.Patch, route, body.ToJsonString()));
        var after = (await fixture.Client.GetFromJsonAsync<JsonObject>(route))!;
        Assert.True(JsonNode.DeepEquals(before, after));
        await using var verify = fixture.CreateContext();
        Assert.Equal(auditCount, await verify.AuditLogs.CountAsync());
    }

    private static async Task SeedAsync(PartialUpdateSqlFixture fixture, params PublicEntity[] entities)
    {
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        db.SysUsers.Add(new SysUser { Username = "prueba-local", Email = "referencias@example.invalid", IsActive = true });
        db.AddRange(entities); await db.SaveChangesAsync();
        Assert.All(entities, entity => Assert.True(entity.Id > 0));
    }

    private static PartialUpdateSqlFixture DirectCatalogFixture() => new()
    {
        ConfigureServices = services =>
        {
            services.AddHttpContextAccessor();
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            services.Configure<MvcOptions>(options => options.Filters.Add<ModelSubmissionFilter>());
            services.AddScoped<IAccessChangeTaskApplicationService>(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                var actor = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
                return new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
            });
        }
    };

    private static void SetSubmissionKey(PartialUpdateSqlFixture fixture, bool include)
    {
        fixture.Client.DefaultRequestHeaders.Remove("Idempotency-Key");
        if (include) fixture.Client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
    }

    private static Person Person(string code) => new() { EmployeeNumber = code, FirstName = code, LastName = "Prueba", EmploymentType = "Employee", EmploymentStatus = "Active" };

    // Otra conexión intenta cambiar una referencia después de validarla y antes del primer INSERT/UPDATE de la ficha.
    // Sólo 1222 acredita que SQL impidió la escritura; cualquier otro error hace fallar la prueba.
    private static async Task<bool> ChangeReferenceAsync<TEntity>(PartialUpdateSqlFixture fixture, long id, string column, object value) where TEntity : PublicEntity
    {
        await using var db = fixture.CreateContext();
        var metadata = db.Model.FindEntityType(typeof(TEntity))!;
        Assert.Contains(column, new[] { "IsDeleted", "Status" });
        await using var connection = new SqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 5;
        command.CommandText = $"SET LOCK_TIMEOUT 300; UPDATE [{metadata.GetSchema()}].[{metadata.GetTableName()}] SET [{column}]=@value WHERE [Id]=@id";
        command.Parameters.AddWithValue("@value", value); command.Parameters.AddWithValue("@id", id);
        try { Assert.Equal(1, await command.ExecuteNonQueryAsync()); return true; }
        catch (SqlException exception) when (exception.Number == 1222) { return false; }
    }

    private interface IProbe { bool AllBlocked { get; } void Arm(); }

    private sealed class BeforeSaveProbe<TEntity>(params Func<Task<bool>>[] attempts) : SaveChangesInterceptor, IProbe where TEntity : PublicEntity
    {
        private bool _armed;
        public bool AllBlocked { get; private set; }
        public void Arm() { _armed = true; AllBlocked = false; }
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (_armed && eventData.Context!.ChangeTracker.Entries<TEntity>().Any(entry => entry.State == EntityState.Modified))
            {
                _armed = false;
                var blocked = new List<bool>();
                foreach (var attempt in attempts) blocked.Add(!await attempt());
                AllBlocked = blocked.All(value => value);
            }
            return result;
        }
    }
}
