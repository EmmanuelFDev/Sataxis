using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class ApplicationRelationPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CollectionNormalizationAndPostAliasPreserveExactIntentAndNoOp()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        var seed = await InitializeAsync(fixture);
        var original = await ApplicationAsync(fixture, seed.Application);
        var state = await StateAsync(fixture, seed.Application);
        var reordered = new
        {
            businessProcessIds = seed.Processes.Reverse().ToArray(), name = "  Aplicación  "
        };
        Assert.Equal(HttpStatusCode.OK, await PatchAsync(fixture, seed.Application, original, reordered));
        Assert.True(JsonNode.DeepEquals(state, await StateAsync(fixture, seed.Application)));

        var replacement = Editable(original);
        replacement["businessProcessIds"] = JsonSerializer.SerializeToNode(reordered.businessProcessIds);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, $"/api/applications/{seed.Application}/update", replacement.ToJsonString()));
        Assert.True(JsonNode.DeepEquals(state, await StateAsync(fixture, seed.Application)));
        foreach (var field in replacement.Select(item => item.Key).Where(field => field != "operationReason").ToArray())
        {
            var missing = (JsonObject)replacement.DeepClone();
            missing.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post,
                $"/api/applications/{seed.Application}/update", missing.ToJsonString()));
        }
        Assert.True(JsonNode.DeepEquals(state, await StateAsync(fixture, seed.Application)));

        Assert.Equal(HttpStatusCode.OK, await PatchAsync(fixture, seed.Application, original,
            new { name = " Editada ", businessProcessIds = reordered.businessProcessIds }));
        var saved = await ApplicationAsync(fixture, seed.Application);
        Assert.Equal("Editada", saved["name"]!.GetValue<string>());
        Assert.NotEqual(original["rowVersion"]!.ToJsonString(), saved["rowVersion"]!.ToJsonString());
        await AssertIntentAsync(fixture, "BusinessApplicationUpdated", ["businessProcessIds", "name"], ["name"]);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post,
            $"/api/applications/{seed.Application}/update", replacement.ToJsonString()));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessReplacementKeepsOmittedInactiveLinksAndNeverRestoresRetiredRows()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        var seed = await InitializeAsync(fixture);
        Guid inactiveId;
        await using (var db = fixture.CreateContext())
        {
            var existing = await db.BusinessProcesses.SingleAsync(item => item.PublicId == seed.Processes[0]);
            existing.Status = "Inactive";
            var inactive = new BusinessProcess { Code = "NOAGREGAR", Name = "Proceso inactivo", Status = "Inactive" };
            db.Add(inactive);
            await db.SaveChangesAsync();
            inactiveId = inactive.PublicId;
        }
        var before = await ApplicationAsync(fixture, seed.Application);
        Assert.Equal(HttpStatusCode.OK, await PatchAsync(fixture, seed.Application, before, new { description = "Conservar vínculos" }));
        var saved = await ApplicationAsync(fixture, seed.Application);
        Assert.True(JsonNode.DeepEquals(before["businessProcessIds"], saved["businessProcessIds"]));
        var state = await StateAsync(fixture, seed.Application);
        foreach (var ids in new[] { new[] { inactiveId }, new[] { Guid.NewGuid() }, new[] { seed.Processes[0], seed.Processes[0] } })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await PatchAsync(fixture, seed.Application, saved,
                new { name = "No persistir", businessProcessIds = ids }));
            Assert.True(JsonNode.DeepEquals(state, await StateAsync(fixture, seed.Application)));
        }
        long[] originalLinks;
        await using (var db = fixture.CreateContext())
            originalLinks = await db.BusinessApplicationBusinessProcesses.Select(link => link.Id).ToArrayAsync();
        Assert.Equal(HttpStatusCode.OK, await PatchAsync(fixture, seed.Application, saved, new { businessProcessIds = Array.Empty<Guid>() }));
        var cleared = await ApplicationAsync(fixture, seed.Application);
        Assert.Empty(cleared["businessProcessIds"]!.AsArray());
        await AssertIntentAsync(fixture, "BusinessApplicationUpdated", ["businessProcessIds"], ["businessProcessIds"]);
        // El proceso sigue inactivo: retirar el vínculo no permite reincorporarlo.
        Assert.Equal(HttpStatusCode.BadRequest, await PatchAsync(fixture, seed.Application, cleared, new { businessProcessIds = new[] { seed.Processes[0] } }));
        Assert.Equal(HttpStatusCode.OK, await PatchAsync(fixture, seed.Application, cleared, new { businessProcessIds = new[] { seed.Processes[1] } }));
        await using (var db = fixture.CreateContext())
        {
            var history = await db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().ToListAsync();
            Assert.All(history.Where(link => originalLinks.Contains(link.Id)), link => Assert.True(link.IsDeleted));
            var active = Assert.Single(history.Where(link => !link.IsDeleted));
            Assert.DoesNotContain(active.Id, originalLinks);
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        }
        var withProcess = await ApplicationAsync(fixture, seed.Application);
        Assert.Equal(HttpStatusCode.OK, await PatchAsync(fixture, seed.Application, withProcess,
            new { businessProcessIds = (Guid[]?)null }));
        Assert.Empty((await ApplicationAsync(fixture, seed.Application))["businessProcessIds"]!.AsArray());
        await AssertIntentAsync(fixture, "BusinessApplicationUpdated", ["businessProcessIds"], ["businessProcessIds"]);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorChangesStayWithinTheirApplicationAndInvalidateTheWholeAggregate()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        var seed = await InitializeAsync(fixture);
        Guid otherApplication;
        await using (var db = fixture.CreateContext())
        {
            var other = new BusinessApplication { Code = "OTRA", Name = "Otra Aplicación", Status = "Active" };
            db.Add(other);
            await db.SaveChangesAsync();
            otherApplication = other.PublicId;
            var connectorId = await db.Connectors.Where(x => x.PublicId == seed.Connectors[0]).Select(x => x.Id).SingleAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = other.Id, ConnectorId = connectorId });
            await db.SaveChangesAsync();
        }
        var otherBefore = await ApplicationAsync(fixture, otherApplication);
        var otherLinks = await ConnectorsAsync(fixture, otherApplication);
        var beforeCreate = await ApplicationAsync(fixture, seed.Application);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, $"/api/applications/{seed.Application}/connectors",
            JsonSerializer.Serialize(Connector(seed.Connectors[1]), new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        var before = await ApplicationAsync(fixture, seed.Application);
        Assert.NotEqual(beforeCreate["rowVersion"]!.ToJsonString(), before["rowVersion"]!.ToJsonString());
        Assert.Equal(HttpStatusCode.Conflict, await PatchAsync(fixture, seed.Application, beforeCreate, new { name = "Obsoleta" }));
        var state = await StateAsync(fixture, seed.Application);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await fixture.SendAsync(HttpMethod.Patch,
            $"/api/applications/{otherApplication}/connectors/{seed.Connectors[1]}", Body(otherBefore, new { notes = "Ajena" })));
        foreach (var connectorId in new[] { seed.Connectors[0] })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post,
                $"/api/applications/{seed.Application}/connectors", JsonSerializer.Serialize(Connector(connectorId))));
            Assert.True(JsonNode.DeepEquals(state, await StateAsync(fixture, seed.Application)));
        }
        var route = $"/api/applications/{seed.Application}/connectors/{seed.Connectors[1]}";
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await fixture.SendAsync(HttpMethod.Put, route, "{}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await fixture.SendAsync(HttpMethod.Patch, route, Body(before, new { notes = "Sin edición" })));
        foreach (var field in new[] { "accessSource", "isPrimaryConnector", "status", "notes" })
        {
            var payload = new JsonObject { ["connectorId"] = seed.Connectors[1].ToString(), [field] = "No admitido" };
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post,
                $"/api/applications/{seed.Application}/connectors", payload.ToJsonString()));
        }
        var links = await ConnectorsAsync(fixture, seed.Application);
        Assert.All(links, link =>
        {
            foreach (var field in new[] { "accessSource", "isPrimaryConnector", "status", "notes" })
                Assert.False(link!.AsObject().ContainsKey(field));
            Assert.Equal(before["rowVersion"]!.GetValue<string>(), link!["rowVersion"]!.GetValue<string>());
        });
        Assert.True(JsonNode.DeepEquals(otherBefore, await ApplicationAsync(fixture, otherApplication)));
        Assert.True(JsonNode.DeepEquals(otherLinks, await ConnectorsAsync(fixture, otherApplication)));
        Assert.True(JsonNode.DeepEquals(state, await StateAsync(fixture, seed.Application)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LateAuditFailureRollsBackConnectorCreationAndCollectionReplacements()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        var seed = await InitializeAsync(fixture);
        var original = await ApplicationAsync(fixture, seed.Application);
        var state = await StateAsync(fixture, seed.Application);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        await using (var db = fixture.CreateContext())
        {
            var audit = new FailAfterPersistingAudit(PartialUpdateSqlFixture.Audit(db));
            var service = Service(db, seed.Requester.ForSubmission(), audit);
            var before = (await service.GetAsync(seed.Application))!;
            var patch = JsonSerializer.Deserialize<PatchRequest<PutBusinessApplicationRequest>>(Body(original,
                new { name = "No persistir", businessProcessIds = Array.Empty<Guid>() }), options)!;
            var update = PartialUpdateContract<PutBusinessApplicationRequest>.Apply(PutBusinessApplicationRequest.From(before), patch, options);
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(seed.Application, update));
            Assert.Equal("Fallo posterior a persistir auditoría.", failure.Message);
            Assert.True(audit.Persisted);
        }
        Assert.True(JsonNode.DeepEquals(state, await StateAsync(fixture, seed.Application)));
        await using (var db = fixture.CreateContext())
        {
            var audit = new FailAfterPersistingAudit(PartialUpdateSqlFixture.Audit(db));
            var service = Service(db, seed.Requester.ForSubmission(), audit);
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CreateConnectorAsync(seed.Application, Connector(seed.Connectors[1])));
            Assert.Equal("Fallo posterior a persistir auditoría.", failure.Message);
            Assert.True(audit.Persisted);
        }
        Assert.True(JsonNode.DeepEquals(state, await StateAsync(fixture, seed.Application)));
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(1, await db.BusinessApplicationConnectors.CountAsync());
            Assert.Equal(2, await db.BusinessApplicationBusinessProcesses.CountAsync());
            Assert.False(await db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().AnyAsync(link => link.IsDeleted));
        }
    }

    private static async Task<Seed> InitializeAsync(PartialUpdateSqlFixture fixture)
    {
        await fixture.InitializeAsync();
        Seed seed;
        LocalModelChangeTestActor requester;
        await using (var db = fixture.CreateContext())
        {
            var platforms = Enumerable.Range(1, 4).Select(index => new TechnicalPlatform
                { Code = $"P{index}", Name = $"Plataforma {index}", Status = "Active" }).ToArray();
            var processes = Enumerable.Range(1, 2).Select(index => new BusinessProcess
                { Code = $"PRO{index}", Name = $"Proceso {index}", Status = "Active" }).ToArray();
            db.AddRange(platforms); db.AddRange(processes);
            await db.SaveChangesAsync();
            var connections = new[]
            {
                new TechnicalConnection { Code = "LOCAL", Name = "Conexión ficticia", TechnicalPlatformId = platforms[0].Id },
                new TechnicalConnection { Code = "AJENA", Name = "Otra conexión ficticia", TechnicalPlatformId = platforms[3].Id }
            };
            db.AddRange(connections);
            await db.SaveChangesAsync();
            var connectors = Enumerable.Range(0, 3).Select(index => new Connector
                { Code = $"C{index}", Name = $"Conector ficticio {index}", TechnicalConnectionId = connections[index == 2 ? 1 : 0].Id, Status = "Active" }).ToArray();
            db.AddRange(connectors);
            await db.SaveChangesAsync();
            // Se parte de una Aplicación efectiva. El alta real puede seguir en cola y
            // no habilita otra propuesta mientras conserve su reserva.
            requester = await LocalModelChangeTestActor.CreateAsync(db);
            var application = new BusinessApplication { Code = "APP", Name = "Aplicación", Description = "Original",
                Criticality = "Medium", Status = "Active", CertificationFrequency = "Quarterly" };
            db.Add(application);
            await db.SaveChangesAsync();
            db.AddRange(processes.Select(process => new BusinessApplicationBusinessProcess
                { BusinessApplicationId = application.Id, BusinessProcessId = process.Id }));
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connectors[0].Id });
            await db.SaveChangesAsync();
            seed = new Seed(requester, application.PublicId, platforms.Take(3).Select(item => item.PublicId).ToArray(),
                processes.Select(item => item.PublicId).ToArray(), connectors.Take(2).Select(item => item.PublicId).ToArray(), connectors[2].PublicId);
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new BusinessApplicationsController(null!, null!, Service(db, requester.ForSubmission()), null!,
                new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, null!), provider.GetRequiredService<IOptions<JsonOptions>>());
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        return seed;
    }

    private static BusinessApplicationManagementService Service(SataxisDbContext db, LocalModelChangeTestActor requester,
        IAuditWriter? audit = null)
    {
        audit ??= PartialUpdateSqlFixture.Audit(db);
        return new(db, audit, new AccessChangeTaskApplicationService(db, requester, audit: audit), new AccessImpactPopulationQuery(db));
    }
    private static SaveBusinessApplicationConnectorRequest Connector(Guid id) =>
        new(id);
    private static async Task<JsonObject> ApplicationAsync(PartialUpdateSqlFixture fixture, Guid id) =>
        (await fixture.Client.GetFromJsonAsync<JsonObject>($"/api/applications/{id}"))!;
    private static async Task<JsonArray> ConnectorsAsync(PartialUpdateSqlFixture fixture, Guid id) =>
        (await fixture.Client.GetFromJsonAsync<JsonArray>($"/api/applications/{id}/connectors"))!;
    private static string Body(JsonObject original, object changes) =>
        JsonSerializer.Serialize(new { rowVersion = original["rowVersion"]!.GetValue<string>(), changes });
    private static Task<HttpStatusCode> PatchAsync(PartialUpdateSqlFixture fixture, Guid id, JsonObject original, object changes) =>
        fixture.SendAsync(HttpMethod.Patch, $"/api/applications/{id}", Body(original, changes));
    private static JsonObject Editable(JsonObject original) => JsonSerializer.SerializeToNode(
        PutBusinessApplicationRequest.From(original.Deserialize<BusinessApplication>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!),
        new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();

    private static async Task<JsonObject> StateAsync(PartialUpdateSqlFixture fixture, Guid application)
    {
        await using var db = fixture.CreateContext();
        return new JsonObject
        {
            ["application"] = await ApplicationAsync(fixture, application), ["connectors"] = await ConnectorsAsync(fixture, application),
            ["audits"] = await db.AuditLogs.CountAsync(), ["tasks"] = await db.ExecutionQueueItems.CountAsync()
        };
    }

    private static async Task AssertIntentAsync(PartialUpdateSqlFixture fixture, string action, string[] requested, string[] changed)
    {
        await using var db = fixture.CreateContext();
        var audit = await db.AuditLogs.Where(item => item.Action == action).OrderByDescending(item => item.Id).FirstAsync();
        var values = JsonNode.Parse(audit.NewValuesJson)!["context"]!;
        Assert.Equal(requested.Order(), values["Intent"]!["RequestedProperties"]!.AsArray().Select(value => value!.GetValue<string>()).Order());
        Assert.Equal(changed.Order(), values["Intent"]!["ChangedProperties"]!.AsArray().Select(value => value!.GetValue<string>()).Order());
    }

    private sealed record Seed(LocalModelChangeTestActor Requester, Guid Application, Guid[] Platforms, Guid[] Processes, Guid[] Connectors, Guid ForeignConnector);

    private sealed class FailAfterPersistingAudit(IAuditWriter inner) : IAuditWriter
    {
        public bool Persisted { get; private set; }

        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            await inner.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
                cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride);
            Persisted = true;
            throw new InvalidOperationException("Fallo posterior a persistir auditoría.");
        }
    }
}
