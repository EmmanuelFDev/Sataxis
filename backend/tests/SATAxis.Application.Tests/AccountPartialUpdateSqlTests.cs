using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccountPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HttpPreservesOwnershipHistoryAndVersionWhileEditingOnlyLogicalFields()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (person, account) = await Seed(fixture);
        await fixture.StartAsync(provider => new PersonApplicationConnectorAccountRecipientsController(Service(provider.GetRequiredService<SataxisDbContext>())));
        var route = $"/api/persons/{person}/applicationconnectoraccountrecipients/accounts/{account}";
        var before = await Read(fixture, account);
        var put = Put(before); var version = Convert.ToBase64String(before.RowVersion);
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, "{\"notes\":\"Nueva\"}")));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var field in new[] { "rowVersion", "username", "domain", "isPrivileged", "notes", "status" })
        {
            var missing = (JsonObject)put.DeepClone(); missing.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, missing.ToJsonString()));
        }
        foreach (var changes in new[] { "{}", "{\"reason\":\"No editable\"}",
                     "{\"personId\":null}",
                     "{\"expiresAt\":\"2026-11-01T10:00:00Z\"}",
                     "{\"notes\":\"A\",\"Notes\":\"B\"}" })
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, changes)));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route + "/update", put.ToJsonString()));
        Assert.Equal(version, Convert.ToBase64String((await Read(fixture, account)).RowVersion));
        await using (var verify = fixture.CreateContext()) Assert.Empty(await verify.AuditLogs.ToListAsync());
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Put, route.Replace(person.ToString(), Guid.NewGuid().ToString()), put.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, "{\"domain\":null,\"isPrivileged\":false,\"notes\":null}")));
        var changed = await Read(fixture, account);
        Assert.Null(changed.Domain); Assert.False(changed.IsPrivileged); Assert.Equal("", changed.Notes);
        Assert.Equal(before.Username, changed.Username); Assert.Equal(before.PersonId, changed.PersonId); Assert.Equal(before.TechnicalPlatformId, changed.TechnicalPlatformId);
        version = Convert.ToBase64String(changed.RowVersion);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route,
            Patch(version, "{\"status\":\"Inactive\",\"notes\":\"Cambio completo\"}")));
        changed = await Read(fixture, account);
        Assert.Equal("Cambio completo", changed.Notes);
        Assert.Equal("Inactive", changed.Status);
        version = Convert.ToBase64String(changed.RowVersion);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route,
            Patch(version, "{\"status\":\"Inactive\"}", "Baja operativa")));
        var inactive = await Read(fixture, account);
        Assert.Equal("Inactive", inactive.Status);
        version = Convert.ToBase64String(inactive.RowVersion);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route,
            Patch(version, "{\"status\":\"Active\"}", "Alta operativa")));
        changed = await Read(fixture, account);
        Assert.Equal("Inactive", changed.Status);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route + "/update", put.ToJsonString()));
        version = Convert.ToBase64String(changed.RowVersion);
        await using (var db = fixture.CreateContext())
        {
            db.Add(new AccessRemediationTask { TaskNumber = "HISTORIA", AccountId = changed.Id, PersonId = changed.PersonId,
                Status = AccessRemediationStatuses.Closed, IsDeleted = true, DeletedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, "{\"username\":\"otra\"}")));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, "{\"notes\":\"Revisada\"}")));
        await using var final = fixture.CreateContext();
        Assert.Equal(4, await final.AuditLogs.CountAsync());
        Assert.Empty(await final.ExecutionQueueItems.ToListAsync());
        Assert.Equal(1, await final.AccessRemediationTasks.IgnoreQueryFilters().CountAsync());
        var audit = JsonSerializer.Serialize(await final.AuditLogs.ToListAsync());
        Assert.Contains("changedProperties", audit, StringComparison.OrdinalIgnoreCase);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AuditFailureRollsBackAccountAndVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (person, id) = await Seed(fixture); var before = await Read(fixture, id);
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).PatchAccountAsync(person, id,
                JsonSerializer.SerializeToElement(new { rowVersion = before.RowVersion, operationReason = "Revisión", changes = new { notes = "No confirmado" } })));
        var after = await Read(fixture, id);
        Assert.Equal(before.Notes, after.Notes); Assert.Equal(before.RowVersion, after.RowVersion);
    }

    private static ApplicationConnectorAccountRecipientAccessService Service(SataxisDbContext db, IAuditWriter? audit = null)
        => new(db, new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), audit ?? PartialUpdateSqlFixture.Audit(db));
    private static async Task<(Guid Person, Guid Account)> Seed(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "CUENTA", FirstName = "Persona", LastName = "Prueba" };
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        db.AddRange(person, platform, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        foreach (var operation in new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate })
            db.ActionGovernancePolicies.Add(new() { Code = operation, Name = operation, EntityType = nameof(Account), OperationType = operation,
                ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        var account = new Account { Username = "cuenta", Domain = "DOM", Notes = "Notas", IsPrivileged = true, PersonId = person.Id, TechnicalPlatformId = platform.Id };
        account.NormalizeUsername(); db.Add(account); await db.SaveChangesAsync();
        return (person.PublicId, account.PublicId);
    }
    private static async Task<Account> Read(PartialUpdateSqlFixture fixture, Guid id)
    { await using var db = fixture.CreateContext(); return await db.Accounts.AsNoTracking().SingleAsync(x => x.PublicId == id); }
    private static JsonObject Put(Account value) => new() { ["rowVersion"] = Convert.ToBase64String(value.RowVersion), ["username"] = value.Username,
        ["domain"] = value.Domain, ["isPrivileged"] = value.IsPrivileged, ["notes"] = value.Notes, ["status"] = value.Status, ["operationReason"] = "Revisión" };
    private static string Patch(string version, string changes, string operationReason = "Revisión") =>
        JsonSerializer.Serialize(new { rowVersion = version, operationReason, changes = JsonNode.Parse(changes) });
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
