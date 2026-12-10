using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AdministrativeCatalogUpdateAuditSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CompanyPreservesExactIntentAcrossAllUpdateRoutes() => VerifyAsync<Company, PutCompanyRequest, CompaniesController>(
        new() { Code = "EMP", Name = "Original", LegalName = "Razón social", TaxId = "123", Description = "Conservar" },
        "companies", (db, audit, tasks) => new(new CrudService<Company>(db, audit), null!,
            new CompanyModelService(db, new CrudService<Company>(db, audit),
                tasks, audit)));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CostCenterPreservesExactIntentAcrossAllUpdateRoutes() => VerifyAsync<CostCenter, PutCostCenterRequest, CostCentersController>(
        new() { Code = "CC", Name = "Original", Status = "Active" }, "costcenters", (db, audit, tasks) =>
        {
            var boundary = new RelationshipPublicBoundaryService(db);
            var lifecycle = new FormalOrganizationLifecycleService(db, audit, boundary, null!);
            return new(new CrudService<CostCenter>(db, audit), null!, lifecycle, boundary,
                new CostCenterApplicationService(db, boundary, lifecycle, audit, tasks: tasks));
        });

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitTypePreservesExactIntentAcrossAllUpdateRoutes() => VerifyAsync<OrganizationUnitType, PutOrganizationUnitTypeRequest, OrganizationUnitTypesController>(
        new() { Code = "TIPO", Name = "Original", Description = "Conservar", Status = "Active" }, "organizationunittypes",
        (db, audit, tasks) => new(new CrudService<OrganizationUnitType>(db, audit), null!, null!, new RelationshipPublicBoundaryService(db),
            new OrganizationUnitTypeModelService(db, new CrudService<OrganizationUnitType>(db, audit), new RelationshipPublicBoundaryService(db), tasks, audit)));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task BusinessProcessPreservesExactIntentAcrossAllUpdateRoutes() => VerifyAsync<BusinessProcess, PutBusinessProcessRequest, BusinessProcessesController>(
        new() { Code = "PROCESO", Name = "Original", Description = "Conservar", Status = "Active" }, "businessprocesses",
        (db, audit, tasks) => new(new CrudService<BusinessProcess>(db, audit), null!, null!, new RelationshipPublicBoundaryService(db), null!, new BusinessProcessModelService(db, new CrudService<BusinessProcess>(db, audit), new RelationshipPublicBoundaryService(db), tasks, audit)));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PlatformPreservesExactIntentAcrossAllUpdateRoutes() => VerifyAsync<TechnicalPlatform, PutTechnicalPlatformRequest, TechnicalPlatformsController>(
        new() { Code = "PLAT", Name = "Original", Description = "Conservar", Status = "Active" }, "technicalplatforms",
        (db, audit, tasks) => new(new CrudService<TechnicalPlatform>(db, audit), null!, new AccessCatalogPublicBoundaryService(db),
            new TechnicalCatalogLifecycleService(db, audit, null!, null!), new TechnicalPlatformModelService(db, new CrudService<TechnicalPlatform>(db, audit), new AccessCatalogPublicBoundaryService(db), tasks, audit)));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ApplicationPreservesExactIntentAcrossAllUpdateRoutes() => VerifyAsync<BusinessApplication, PutBusinessApplicationRequest, BusinessApplicationsController>(
        new() { Code = "APP", Name = "Original", Description = "Conservar", Status = "Active" }, "applications",
        (db, audit, tasks) => new(null!, null!, new BusinessApplicationManagementService(db, audit, tasks: tasks), null!,
            new TechnicalCatalogLifecycleService(db, audit, null!, null!)));

    // Se comparte sólo el escenario técnico. Cada acción HTTP usa el PUT propio de su entidad.
    private static async Task VerifyAsync<TEntity, TPut, TController>(TEntity entity, string resource,
        Func<SataxisDbContext, IAuditWriter, AccessChangeTaskApplicationService, TController> controller)
        where TEntity : PublicEntity where TPut : PutRequest where TController : class
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var user = new SysUser { Username = "editor-catalogo", Email = "editor@example.invalid", IsActive = true };
        await using (var seed = fixture.CreateContext())
        {
            seed.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            seed.Add(user);
            seed.Add(entity);
            await seed.SaveChangesAsync();
            Assert.True(entity.Id > 0);
        }
        var failAudit = false;
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            // Cada petición tiene un solicitante persistido y su propia clave de envío local.
            IAuditWriter writer = PartialUpdateSqlFixture.Audit(db);
            if (failAudit) writer = new FailingAfterAudit(writer);
            var actor = new ChangeTaskTestActor(user, SysRoleCodes.SuperAdministrator) { ModelSubmissionKey = Guid.NewGuid() };
            return controller(db, writer, new AccessChangeTaskApplicationService(db, actor, audit: writer));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/{resource}/{entity.PublicId}";
        var modelAuditAction = entity is BusinessApplication ? "BusinessApplicationUpdated" : "Update";
        var fields = PartialUpdateContract<TPut>.EditablePropertyNames(Json).ToArray();
        var confirmed = await ReadPutAsync();
        var auditCount = 0;

        foreach (var method in new[] { HttpMethod.Patch, HttpMethod.Put, HttpMethod.Post })
        {
            var version = confirmed["rowVersion"]!.GetValue<string>();
            var name = "Edición " + method.Method;
            var request = confirmed.DeepClone().AsObject(); request["name"] = name;
            var changes = new JsonObject { ["name"] = name, ["code"] = confirmed["code"]!.DeepClone() };
            var body = method == HttpMethod.Patch ? Patch(version, changes) : request.ToJsonString();
            var target = method == HttpMethod.Post ? route + "/update" : route;
            using var response = await fixture.Client.SendAsync(new HttpRequestMessage(method, target)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            var saved = await ReadPutAsync();
            Assert.NotEqual(version, saved["rowVersion"]!.GetValue<string>());
            request["rowVersion"] = saved["rowVersion"]!.DeepClone();
            Assert.True(JsonNode.DeepEquals(request, saved), "La edición no debe alterar otros campos del contrato propio.");
            await AssertAuditAsync(++auditCount, method == HttpMethod.Patch ? ["name", "code"] : fields, ["name"]);

            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(method, target, body));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route,
                Patch(saved["rowVersion"]!.GetValue<string>(), new() { ["name"] = name, ["code"] = saved["code"]!.DeepClone() })));
            Assert.True(JsonNode.DeepEquals(saved, await ReadPutAsync()));
            await using (var verify = fixture.CreateContext()) Assert.Equal(auditCount,
                await verify.AuditLogs.CountAsync(value => value.Action == modelAuditAction && value.TargetEntityType == typeof(TEntity).Name));
            confirmed = saved;
        }

        // Dos editores parten de la misma versión; sólo uno puede confirmar su intención.
        var concurrentVersion = confirmed["rowVersion"]!.GetValue<string>();
        var results = await Task.WhenAll(new[] { "Primer editor", "Segundo editor" }.Select(name =>
            fixture.SendAsync(HttpMethod.Patch, route, Patch(concurrentVersion, new() { ["name"] = name }))));
        Assert.Single(results, status => status == HttpStatusCode.OK);
        Assert.Single(results, status => status == HttpStatusCode.Conflict);
        await AssertAuditAsync(++auditCount, ["name"], ["name"]);
        confirmed = await ReadPutAsync();

        // Fallar después de persistir la auditoría real debe revertir ambos registros y la versión.
        failAudit = true;
        using (var response = await fixture.Client.SendAsync(new HttpRequestMessage(HttpMethod.Patch, route)
        {
            Content = new StringContent(Patch(confirmed["rowVersion"]!.GetValue<string>(), new() { ["name"] = "No persistir" }), Encoding.UTF8, "application/json")
        })) Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(JsonNode.DeepEquals(confirmed, await ReadPutAsync()));
        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal(auditCount,
                await verify.AuditLogs.CountAsync(value => value.Action == modelAuditAction && value.TargetEntityType == typeof(TEntity).Name));
            var changes = await verify.ModelChangeRequests.AsNoTracking()
                .Where(x => x.EntityType == typeof(TEntity).Name && x.EntityId == entity.Id).ToListAsync();
            Assert.Equal(auditCount, changes.Count);
            Assert.All(changes, change => Assert.Equal(ModelChangeRequestStatuses.Applied, change.Status));
            Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
        }

        async Task<JsonObject> ReadPutAsync()
        {
            var response = (await fixture.Client.GetFromJsonAsync<JsonObject>(route))!;
            var put = new JsonObject { ["rowVersion"] = response["rowVersion"]!.DeepClone() };
            foreach (var field in fields)
            {
                if (field == "reason")
                {
                    put[field] = null;
                    continue;
                }
                if (field == "personIds")
                {
                    Assert.True(response.ContainsKey("persons"), $"La respuesta de {resource} debe incluir persons.");
                    put[field] = new JsonArray(response["persons"]!.AsArray()
                        .Select(person => JsonValue.Create(person!["id"]!.GetValue<Guid>())).ToArray());
                }
                else
                {
                    Assert.True(response.ContainsKey(field), $"La respuesta de {resource} debe incluir {field}.");
                    put[field] = response[field]?.DeepClone();
                }
            }
            return put;
        }

        async Task AssertAuditAsync(int count, string[] requested, string[] changed)
        {
            await using var verify = fixture.CreateContext();
            var audits = await verify.AuditLogs.Where(value => value.Action == modelAuditAction && value.TargetEntityType == typeof(TEntity).Name)
                .OrderBy(value => value.Id).ToListAsync();
            Assert.Equal(count, audits.Count);
            using var payload = JsonDocument.Parse(audits[^1].NewValuesJson);
            var context = payload.RootElement.EnumerateObject().Single(property => property.Name.Equals("context", StringComparison.OrdinalIgnoreCase)).Value;
            var key = entity is BusinessApplication or CostCenter ? "Intent" : "UpdateIntent";
            var intent = context.EnumerateObject().SingleOrDefault(property => property.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
            Assert.True(intent.Value.ValueKind == JsonValueKind.Object, $"La auditoría de {resource} debe conservar la intención de edición.");
            Assert.Equal(requested.Order(), Values("RequestedProperties").Order());
            Assert.Equal(changed.Order(), Values("ChangedProperties").Order());
            string[] Values(string property) => intent.Value.EnumerateObject().Single(value => value.Name.Equals(property, StringComparison.OrdinalIgnoreCase))
                .Value.EnumerateArray().Select(value => value.GetString()!).ToArray();
        }
    }

    private static string Patch(string version, JsonObject changes) => new JsonObject { ["rowVersion"] = version, ["changes"] = changes }.ToJsonString();

    private sealed class FailingAfterAudit(IAuditWriter inner) : IAuditWriter
    {
        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            await inner.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification, cancellationToken,
                module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride);
            throw new IOException("Fallo simulado después de persistir la auditoría.");
        }
    }
}
