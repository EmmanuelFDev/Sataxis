using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class AccessPolicyExceptionPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HttpUsesOwnContractAndOriginalVersionWithoutApplyingTheProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (id, actor) = await Seed(fixture);
        await fixture.StartAsync(provider => new AccessPolicyExceptionsController(null!, null!,
            Service(provider.GetRequiredService<SataxisDbContext>(), actor), null!));
        var route = $"/api/accesspolicyexceptions/{id}";
        var before = await Read(fixture, id);
        var put = JsonSerializer.SerializeToNode(Editable(before), Json)!.AsObject();
        var patch = Patch(before, new { justification = "Motivo revisado" });
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, patch));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var field in new[] { "rowVersion", "justification", "expiresAt" })
        {
            var missing = (JsonObject)put.DeepClone(); missing.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, missing.ToJsonString()));
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route + "/update", missing.ToJsonString()));
        }
        foreach (var field in new[] { "id", "certificationCampaignId", "certificationItemId", "accessDeviationId", "status", "approvedBySysUserId", "isDeleted", "rowVersion" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
                Patch(before, new Dictionary<string, object?> { [field] = null })));
            if (field == "rowVersion") continue;
            var extra = (JsonObject)put.DeepClone(); extra[field] = null;
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, extra.ToJsonString()));
        }
        foreach (var changes in new[] { "{}", "{\"justification\":null}", "{\"justification\":\" \"}",
                     "{\"expiresAt\":null}", "{\"expiresAt\":\"2000-01-01T00:00:00Z\"}",
                     "{\"justification\":\"A\",\"Justification\":\"B\"}" })
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
                "{\"rowVersion\":\"" + Convert.ToBase64String(before.RowVersion) + "\",\"changes\":" + changes + "}"));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, "{\"changes\":{\"justification\":\"Revisión\"}}"));
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Put, route.Replace(id.ToString(), Guid.NewGuid().ToString()), put.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route + "/update", put.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before, new { justification = "  Motivo original  " })));
        await using (var db = fixture.CreateContext())
        { Assert.Empty(await db.AuditLogs.ToListAsync()); Assert.Empty(await db.ExecutionQueueItems.ToListAsync()); }
        Assert.Equal(before.RowVersion, (await Read(fixture, id)).RowVersion);

        // Cambio ABA: volver al texto original no vuelve a la versión leída.
        await using (var db = fixture.CreateContext())
        {
            var entity = await db.AccessPolicyExceptions.SingleAsync();
            entity.Justification = "Cambio concurrente"; await db.SaveChangesAsync();
            entity.Justification = before.Justification; await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route + "/update", put.ToJsonString()));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, patch));
        before = await Read(fixture, id);
        Assert.Equal(HttpStatusCode.Created, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before, new { justification = "Motivo revisado" })));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(before, new { justification = "Otra propuesta" })));
        var unchanged = await Read(fixture, id);
        Assert.Equal(before.Justification, unchanged.Justification); Assert.Equal(before.RowVersion, unchanged.RowVersion);
        await using var verify = fixture.CreateContext();
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync();
        var after = JsonSerializer.Deserialize<AccessPolicyExceptionChangeSnapshot>(snapshot.AfterJson)!;
        Assert.Null(snapshot.AppliedAt);
        Assert.Equal(Convert.ToBase64String(before.RowVersion), after.BaseRowVersion);
        Assert.Equal(new[] { "justification" }, after.UpdateIntent!.RequestedProperties);
        Assert.Equal(new[] { "justification" }, after.UpdateIntent.ChangedProperties);
        Assert.Equal(before.ExpiresAt, after.ExpiresAt);
        Assert.Single(await verify.AuditLogs.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerChecksVersionAndIntentThenCheckpointsWithoutReplayingLaterChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (id, actor) = await Seed(fixture); var before = await Read(fixture, id);
        await using (var db = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, actor).PatchAsync(id,
                JsonSerializer.Deserialize<JsonElement>(Patch(before, new { justification = "Aprobada" })))).Status);
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync();
            var originalPayload = task.PayloadJson;
            var invalid = JsonNode.Parse(originalPayload)!.AsObject(); invalid.Remove("baseRowVersion");
            task.PayloadJson = invalid.ToJsonString(); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, actor).ApplyChangeByInternalIdAsync(before.Id, task.Id)).Status);
            db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
            invalid = JsonNode.Parse(originalPayload)!.AsObject();
            invalid["updateIntent"] = new JsonObject { ["requestedProperties"] = new JsonArray("status"), ["changedProperties"] = new JsonArray("status") };
            task.PayloadJson = invalid.ToJsonString(); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, actor).ApplyChangeByInternalIdAsync(before.Id, task.Id)).Status);
            db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
            task.PayloadJson = originalPayload; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, actor).ApplyChangeByInternalIdAsync(before.Id, task.Id)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Equal("Aprobada", (await db.AccessPolicyExceptions.SingleAsync()).Justification);
            var entity = await db.AccessPolicyExceptions.SingleAsync(); entity.Justification = "Edición posterior";
            await db.SaveChangesAsync();
        }
        var after = await Read(fixture, id);
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync();
            var auditCount = await db.AuditLogs.CountAsync();
            var result = await Service(db, actor).ApplyChangeByInternalIdAsync(before.Id, task.Id);
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            Assert.False(JsonSerializer.SerializeToElement(result.Value).GetProperty("applied").GetBoolean());
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
        }
        var retried = await Read(fixture, id);
        Assert.Equal(after.RowVersion, retried.RowVersion); Assert.Equal("Edición posterior", retried.Justification);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerRejectsStaleProposalEvenWhenBusinessValuesReturnToOriginal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (id, actor) = await Seed(fixture); var before = await Read(fixture, id);
        await using (var db = fixture.CreateContext())
        {
            var request = Editable(before); request.ExpiresAt = before.ExpiresAt.AddDays(2);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, actor).UpdateAsync(id, request)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var entity = await db.AccessPolicyExceptions.SingleAsync();
            entity.Justification = "Temporal"; await db.SaveChangesAsync();
            entity.Justification = before.Justification; await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync();
            Assert.Equal(ExecutionOperationTypes.ExtendValidity, task.OperationType);
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, actor).ApplyChangeByInternalIdAsync(before.Id, task.Id)).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(before.ExpiresAt, (await verify.AccessPolicyExceptions.SingleAsync()).ExpiresAt);
        Assert.Single(await verify.AuditLogs.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AuditFailureRollsBackProposalAndWorkerApplicationIndependently()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (id, actor) = await Seed(fixture); var before = await Read(fixture, id);
        var request = Editable(before); request.Justification = "Cambio aprobado";
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, actor, new FailingAudit()).UpdateAsync(id, request));
        await using (var db = fixture.CreateContext())
        { Assert.Empty(await db.ExecutionQueueItems.ToListAsync()); Assert.Empty(await db.AccessChangeEntitySnapshots.ToListAsync()); }
        Assert.Equal(before.RowVersion, (await Read(fixture, id)).RowVersion);
        await using (var db = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, actor).UpdateAsync(id, request)).Status);
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, actor, new FailingAudit()).ApplyChangeByInternalIdAsync(before.Id, task.Id));
        }
        await using var verify = fixture.CreateContext();
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(before.RowVersion, (await verify.AccessPolicyExceptions.SingleAsync()).RowVersion);
        Assert.Equal(before.Justification, (await verify.AccessPolicyExceptions.SingleAsync()).Justification);
        Assert.Single(await verify.AuditLogs.ToListAsync());
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static AccessPolicyExceptionLifecycleService Service(SataxisDbContext db, Actor actor, IAuditWriter? audit = null)
        => new(db, new AccessChangeTaskApplicationService(db, actor), audit ?? PartialUpdateSqlFixture.Audit(db));
    private static PutAccessPolicyExceptionRequest Editable(AccessPolicyException entity)
        => new() { Justification = entity.Justification, ExpiresAt = entity.ExpiresAt, RowVersion = entity.RowVersion };
    private static string Patch(AccessPolicyException entity, object changes) => JsonSerializer.Serialize(new { entity.RowVersion, changes }, Json);
    private static async Task<AccessPolicyException> Read(PartialUpdateSqlFixture fixture, Guid id)
    { await using var db = fixture.CreateContext(); return await db.AccessPolicyExceptions.AsNoTracking().SingleAsync(x => x.PublicId == id); }
    private static async Task<(Guid Id, Actor Actor)> Seed(PartialUpdateSqlFixture fixture)
    {
        var actor = new Actor(); await using var db = fixture.CreateContext();
        var user = new SysUser { PublicId = actor.SysUserPublicId!.Value, Username = actor.Username, DisplayName = "Administrador de pruebas", IsActive = true };
        db.AddRange(user, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var entity = new AccessPolicyException { Justification = "Motivo original", ExpiresAt = DateTimeOffset.UtcNow.AddDays(5),
            Status = "Active", ApprovedBySysUserId = user.Id };
        db.Add(entity); await db.SaveChangesAsync(); return (entity.PublicId, actor);
    }
    private sealed class Actor : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public string Username => "editor-excepciones";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "edicion-excepciones";
        public string RequestPath => "/tests/excepciones";
        public string HttpMethod => "PATCH";
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
