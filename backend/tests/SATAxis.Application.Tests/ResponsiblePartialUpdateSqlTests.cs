using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ResponsiblePartialUpdateSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RetiredAssignmentRouteCannotBypassTheEntityUpdateContract()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var person = new Person { EmployeeNumber = "RESP", FirstName = "Persona", LastName = "Responsable" };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        await using (var db = fixture.CreateContext())
        {
            db.AddRange(person, platform);
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => new ResponsiblesController(new ResponsibleManagementService(
            new EfApplicationDataSession(provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>()))));
        fixture.SetRole("PERFIL_SIN_CONCESIONES");
        using (var denied = await fixture.Client.GetAsync("/api/responsibles"))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var rows = (await fixture.Client.GetFromJsonAsync<ResponsibleRow[]>("/api/responsibles"))!;
        Assert.Equal(3, rows.Length);
        Assert.All(rows, row =>
        {
            Assert.Equal(platform.PublicId, row.ObjectId);
            Assert.Equal(platform.RowVersion, row.RowVersion);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Post, "/api/responsibles/assign",
            System.Text.Json.JsonSerializer.Serialize(new
            {
                scope = "Plataforma Técnica", objectId = platform.PublicId,
                ownerField = "functionalOwnerPersonId", personId = person.PublicId
            })));
        await using var verification = fixture.CreateContext();
        var persisted = await verification.TechnicalPlatforms.SingleAsync();
        Assert.Null(persisted.FunctionalOwnerPersonId);
        Assert.Equal(platform.RowVersion, persisted.RowVersion);
        Assert.Empty(await verification.AuditLogs.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PlatformResponsibilitiesUseTheirOwnVersionedContract() => VerifyAsync<TechnicalPlatform, PutTechnicalPlatformRequest, TechnicalPlatformsController>(
        new() { Code = "PLAT", Name = "Original", Description = "Conservar", Status = "Active" }, "technicalplatforms",
        ["functionalOwnerPersonId", "technicalOwnerPersonId", "securityOwnerPersonId"], db =>
            new(new CrudService<TechnicalPlatform>(db, PartialUpdateSqlFixture.Audit(db)), null!, new AccessCatalogPublicBoundaryService(db),
                new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, null!), new TechnicalPlatformModelService(db, new CrudService<TechnicalPlatform>(db, PartialUpdateSqlFixture.Audit(db)), new AccessCatalogPublicBoundaryService(db), null!, PartialUpdateSqlFixture.Audit(db))));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ApplicationResponsibilitiesUseTheirOwnVersionedContract() => VerifyAsync<BusinessApplication, PutBusinessApplicationRequest, BusinessApplicationsController>(
        new() { Code = "APP", Name = "Original", Description = "Conservar", Status = "Active" }, "applications",
        ["functionalOwnerPersonId", "technicalOwnerPersonId"], db =>
            new(null!, null!, new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db)), null!,
                new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)));

    // Sólo se reutiliza la mecánica de prueba. Cada controlador conserva su contrato de entidad.
    private static async Task VerifyAsync<TEntity, TPut, TController>(TEntity entity, string resource, string[] fields,
        Func<SataxisDbContext, TController> controller) where TEntity : PublicEntity where TPut : PutRequest where TController : class
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var people = Enumerable.Range(0, fields.Length * 2).Select(index => new Person { EmployeeNumber = $"RESP-{index}", FirstName = "Persona", LastName = $"Responsable {index}" }).ToArray();
        var deleted = new Person { EmployeeNumber = "ELIM", FirstName = "Persona", LastName = "Eliminada", IsDeleted = true };
        await using (var db = fixture.CreateContext())
        {
            db.AddRange([entity, deleted, .. people]);
            await db.SaveChangesAsync();
            if (entity is TechnicalPlatform seededPlatform)
            {
                db.Add(new ActionGovernancePolicy { Code = "PLATAFORMA_INMEDIATA", Name = "Edición inmediata de prueba",
                    EntityType = nameof(TechnicalPlatform), OperationType = ExecutionOperationTypes.UpdateAttributes,
                    ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
                seededPlatform.FunctionalOwnerPersonId = people[3].Id;
                seededPlatform.TechnicalOwnerPersonId = people[4].Id;
                seededPlatform.SecurityOwnerPersonId = people[5].Id;
                await db.SaveChangesAsync();
            }
            if (entity is BusinessApplication application)
            {
                await ApplicationModelSqlTestPolicies.UseImmediateAsync(db);
                application.FunctionalOwnerPersonId = people[2].Id;
                application.TechnicalOwnerPersonId = people[3].Id;
                var platform = new TechnicalPlatform { Code = "BASE", Name = "Base", Status = "Active" };
                var process = new BusinessProcess { Code = "PROCESO", Name = "Conservar proceso" };
                db.AddRange(platform, process); await db.SaveChangesAsync();
                var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", TechnicalPlatformId = platform.Id };
                db.Add(connection); await db.SaveChangesAsync();
                var connector = new Connector { Code = "C", Name = "Conector", TechnicalConnectionId = connection.Id };
                db.Add(connector); await db.SaveChangesAsync();
                db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
                db.Add(new BusinessApplicationBusinessProcess { BusinessApplicationId = application.Id, BusinessProcessId = process.Id });
                await db.SaveChangesAsync();
            }
        }
        await fixture.StartAsync(provider => controller(provider.GetRequiredService<SataxisDbContext>()));
        var route = $"/api/{resource}/{entity.PublicId}";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, "{}"));
        fixture.SetRole("SoloLectura");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Patch, route, "{}"));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var allowed = PartialUpdateContract<TPut>.EditablePropertyNames(Json);
        var auditCount = 0;
        var initial = await ReadAsync();
        // La misma Persona no ocupa simultáneamente dos funciones de la misma entidad.
        var conflict = await fixture.SendAsync(HttpMethod.Patch, route,
            Patch(initial["rowVersion"]!.GetValue<string>(), "technicalOwnerPersonId", initial["functionalOwnerPersonId"]!.GetValue<Guid>()));
        Assert.Equal(HttpStatusCode.BadRequest, conflict);
        Assert.True(JsonNode.DeepEquals(initial, await ReadAsync()));
        await using (var db = fixture.CreateContext()) Assert.Empty(await db.AuditLogs.ToListAsync());
        for (var index = 0; index < fields.Length; index++)
        {
            var field = fields[index];
            var before = await ReadAsync();
            var version = before["rowVersion"]!.GetValue<string>();
            await using (var db = fixture.CreateContext())
            {
                var rows = await new ResponsibleManagementService(new EfApplicationDataSession(db)).GetAllAsync();
                var row = Assert.Single(rows.Where(value => value.ObjectId == entity.PublicId && value.OwnerField == field));
                Assert.Equal(version, Convert.ToBase64String(row.RowVersion));
                Assert.Equal(resource == "applications" ? "Aplicación" : "Plataforma Técnica", row.Scope);
            }
            foreach (var json in new[] { "{}", Patch(version, "isDeleted", true), Patch(version, "ownerField", field) })
                Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, json));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, field, people[index].PublicId)));
            var after = await ReadAsync();
            Assert.Equal(people[index].PublicId, after[field]!.GetValue<Guid>());
            Assert.NotEqual(version, after["rowVersion"]!.GetValue<string>());
            foreach (var preserved in allowed.Where(value => value != field))
                Assert.True(JsonNode.DeepEquals(before[preserved], after[preserved]), $"Se modificó el campo omitido {preserved}.");
            await AssertAuditAsync(++auditCount, field);
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, field, null)));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(after["rowVersion"]!.GetValue<string>(), field, people[index].PublicId)));
            Assert.True(JsonNode.DeepEquals(after, await ReadAsync()));
            await AssertAuditAsync(auditCount, field);

            // Quitar un responsable no vacía los demás ni modifica plataformas/procesos asociados.
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(after["rowVersion"]!.GetValue<string>(), field, null)));
            var cleared = await ReadAsync();
            Assert.Null(cleared[field]);
            foreach (var preserved in allowed.Where(value => value != field))
                Assert.True(JsonNode.DeepEquals(after[preserved], cleared[preserved]));
            await AssertAuditAsync(++auditCount, field);
            var invalidReference = await fixture.SendAsync(HttpMethod.Patch, route, Patch(cleared["rowVersion"]!.GetValue<string>(), field, deleted.PublicId));
            Assert.True(invalidReference is HttpStatusCode.NotFound or HttpStatusCode.BadRequest);
            Assert.True(JsonNode.DeepEquals(cleared, await ReadAsync()));
            await AssertAuditAsync(auditCount, field);
        }
        await using var final = fixture.CreateContext();
        Assert.Empty(await final.ExecutionQueueItems.ToListAsync());
        if (entity is BusinessApplication)
        {
            Assert.Equal("Original", (await final.BusinessApplications.SingleAsync()).Name);
            Assert.Single(await final.BusinessApplicationConnectors.ToListAsync());
            Assert.Single(await final.BusinessApplicationBusinessProcesses.ToListAsync());
        }

        async Task<JsonObject> ReadAsync() => JsonNode.Parse(await fixture.Client.GetStringAsync(route))!.AsObject();
        async Task AssertAuditAsync(int count, string field)
        {
            await using var db = fixture.CreateContext();
            var audits = await db.AuditLogs.OrderBy(value => value.Id).ToListAsync();
            var updateAction = resource == "applications" ? "BusinessApplicationUpdated" : "Update";
            var reasonAction = resource == "applications" ? "SaveBusinessApplicationDefinition" : "UpdateTechnicalPlatform";
            Assert.Equal(count, audits.Count(value => value.Action == updateAction));
            Assert.Equal(count, audits.Count(value => value.Action == reasonAction));
            Assert.Equal(count * 2, audits.Count);
            var intent = JsonNode.Parse(audits.Last(value => value.Action == updateAction).NewValuesJson)!["Intent"]!;
            Assert.Equal(new[] { field }, intent["RequestedProperties"]!.AsArray().Select(value => value!.GetValue<string>()));
            Assert.Equal(new[] { field }, intent["ChangedProperties"]!.AsArray().Select(value => value!.GetValue<string>()));
        }
    }

    private static string Patch(string version, string field, object? value) => JsonSerializer.Serialize(new
    { rowVersion = version, changes = new Dictionary<string, object?> { [field] = value } });
}
