using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class WorkerSettingsPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConfigurationIsAtomicVersionedAndDoesNotChangeRuntimeCommands()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new ExecutionQueueController(null!, null!, new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db)),
                provider.GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>());
        });
        const string route = "/api/executionqueue/settings";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, "{}"));
        fixture.SetRole("Lectura");
        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post, HttpMethod.Patch })
            Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(method, method == HttpMethod.Post ? route + "/update" : route, "{}"));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var original = (await fixture.Client.GetFromJsonAsync<WorkerRuntimeSettingsDto>(route))!;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var replacement = JsonSerializer.SerializeToNode(PutWorkerSettingsRequest.From(original), json)!.AsObject();
        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post })
        {
            var target = method == HttpMethod.Post ? route + "/update" : route;
            foreach (var field in replacement.Select(property => property.Key).Where(field => field != "operationReason"))
            {
                var missing = (JsonObject)replacement.DeepClone();
                missing.Remove(field);
                Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(method, target, missing.ToJsonString()));
            }
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(method, target, replacement.ToJsonString()));
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(method, target,
                replacement.ToJsonString().Replace("\"maxConcurrency\":", "\"MAXCONCURRENCY\":2,\"maxConcurrency\":")));
        }
        foreach (var invalid in new[] { "{}", "{\"paused\":true}", "{\"configVersion\":1}", "{\"threads\":0}", "{\"threads\":33}",
            "{\"threads\":null}", "{\"logLevel\":\"Inventado\"}", "{\"queues\":[]}", "{\"queues\":null}", "{\"queues\":[null]}",
            "{\"threads\":2,\"THREADS\":3}" })
            Assert.Equal(HttpStatusCode.BadRequest, await PatchAsync(original, invalid));
        foreach (var field in replacement["queues"]![0]!.AsObject().Select(property => property.Key).ToArray())
        {
            var queues = replacement["queues"]!.DeepClone();
            queues[0]!.AsObject().Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await PatchAsync(original, new JsonObject { ["queues"] = queues }.ToJsonString()));
        }
        foreach (var invalid in new Action<JsonArray>[] {
            queues => queues[0]!["maxConcurrency"] = 0,
            queues => queues[0]!["queueName"] = "desconocida",
            queues => queues[1]!["queueName"] = queues[0]!["queueName"]!.DeepClone(),
            queues => queues[0]!["propiedadAjena"] = true,
            queues => { foreach (var queue in queues) queue!["enabled"] = false; } })
        {
            var queues = replacement["queues"]!.DeepClone().AsArray();
            invalid(queues);
            Assert.Equal(HttpStatusCode.BadRequest, await PatchAsync(original, new JsonObject { ["queues"] = queues }.ToJsonString()));
        }
        Assert.Equal(original.RowVersion, (await fixture.Client.GetFromJsonAsync<WorkerRuntimeSettingsDto>(route))!.RowVersion);
        await using (var db = fixture.CreateContext()) Assert.Empty(await db.AuditLogs.ToListAsync());
        Assert.Equal(HttpStatusCode.OK, await PatchAsync(original, "{\"threads\":5}"));
        var saved = (await fixture.Client.GetFromJsonAsync<WorkerRuntimeSettingsDto>(route))!;
        Assert.Equal(5, saved.Threads);
        Assert.Equal(original.Paused, saved.Paused);
        Assert.Equal(original.Queues, saved.Queues);
        Assert.Equal(original.ConfigVersion + 1, saved.ConfigVersion);
        Assert.Equal(HttpStatusCode.Conflict, await PatchAsync(original, "{\"threads\":6}"));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, replacement.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await PatchAsync(saved, "{\"threads\":5}"));
        Assert.Equal(saved.RowVersion, (await fixture.Client.GetFromJsonAsync<WorkerRuntimeSettingsDto>(route))!.RowVersion);
        await using (var db = fixture.CreateContext())
        {
            var audit = await db.AuditLogs.SingleAsync();
            var evidence = JsonSerializer.Serialize(audit);
            Assert.Contains("RequestedProperties", evidence);
            Assert.Contains("ChangedProperties", evidence);
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ExecutionQueueService(db, audit: new FailingAudit())
                .UpdateSettingsAsync(PutWorkerSettingsRequest.From(saved with { Threads = 6 })));
        }
        var afterRollback = (await fixture.Client.GetFromJsonAsync<WorkerRuntimeSettingsDto>(route))!;
        Assert.Equal(saved.RowVersion, afterRollback.RowVersion);
        Assert.Equal(5, afterRollback.Threads);
        await using (var db = fixture.CreateContext())
            await new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db)).PauseGlobalAsync("Prueba aislada");
        Assert.Equal(HttpStatusCode.Conflict, await PatchAsync(saved, "{\"lockMinutes\":11}"));
        var paused = (await fixture.Client.GetFromJsonAsync<WorkerRuntimeSettingsDto>(route))!;
        Assert.True(paused.Paused);
        Assert.Equal(HttpStatusCode.OK, await PatchAsync(paused, "{\"lockMinutes\":11}"));
        Assert.True((await fixture.Client.GetFromJsonAsync<WorkerRuntimeSettingsDto>(route))!.Paused);

        Task<HttpStatusCode> PatchAsync(WorkerRuntimeSettingsDto baseline, string changes)
            => fixture.SendAsync(HttpMethod.Patch, route, "{\"rowVersion\":\"" + Convert.ToBase64String(baseline.RowVersion) + "\",\"changes\":" + changes + "}");
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
