using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class GovernancePolicyPartialUpdateSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task AccessPolicyHttpKeepsScopeAndActivationAndRejectsStaleOrForeignFields() => VerifyHttpAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ActionPolicyHttpKeepsAuthorityAndRejectsStaleOrForeignFields() => VerifyHttpAsync(true);

    private static async Task VerifyHttpAsync(bool action)
    {
        SysUser? readUser = null;
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddScoped<IUserNotificationCenterService>(provider =>
                new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), new PolicyReader(readUser!)))
        };
        await fixture.InitializeAsync();
        var id = await SeedAsync(fixture, action);
        if (action)
        {
            readUser = await SeedActionReaderAsync(fixture);
            await fixture.StartAsync(provider => new AccessChangeTasksController(
                Actions(provider.GetRequiredService<SataxisDbContext>()), null!,
                policyModel: Models(provider.GetRequiredService<SataxisDbContext>())));
        }
        else
            await fixture.StartAsync(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new AccessGovernancePoliciesController(new CrudService<AccessGovernancePolicy>(db, PartialUpdateSqlFixture.Audit(db)),
                    null!, Access(db), new AccessCatalogPublicBoundaryService(db), Models(db));
            });
        var route = action ? $"/api/accesschangetasks/actiongovernance/policies/{id}" : $"/api/accessgovernancepolicies/{id}";
        var put = await ReadPutAsync(fixture, id, action);
        var version = put["rowVersion"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var field in new[] { "rowVersion", "code", action ? "status" : "connectorId" })
        {
            var incomplete = (JsonObject)put.DeepClone(); incomplete.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, incomplete.ToJsonString()));
        }
        var foreign = (JsonObject)put.DeepClone(); foreign[action ? "connectorId" : "entityType"] = "ajeno";
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, foreign.ToJsonString()));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new())));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
            "{\"rowVersion\":\"" + version + "\",\"changes\":{\"name\":\"A\",\"Name\":\"B\"}}"));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["isDeleted"] = true })));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["name"] = null })));
        // El no-op no desactiva, no escribe auditoría ni altera la versión.
        Assert.True(HttpStatusCode.OK == await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()), fixture.LastResponseBody);
        Assert.Equal(version, (await ReadPutAsync(fixture, id, action))["rowVersion"]!.GetValue<string>());
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.AuditLogs.ToListAsync());
            if (!action) Assert.Equal("Active", (await db.AccessGovernancePolicies.SingleAsync()).Status);
        }
        var invalid = action ? new JsonObject { ["status"] = "Active", ["requiredApprovalCount"] = 999 }
            : new JsonObject { ["appliesToGrant"] = false, ["appliesToRevoke"] = false };
        invalid["name"] = "No debe persistir";
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, invalid)));
        if (action)
        {
            var operation = put["operationTypes"]?.AsArray().FirstOrDefault() ?? put["operationType"];
            Assert.NotNull(operation);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
                Patch(version, new() { ["operationTypes"] = new JsonArray(operation!.DeepClone(), operation.DeepClone()) })));
        }
        Assert.Equal("Política inicial", (await ReadPutAsync(fixture, id, action))["name"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["name"] = "Política editada" })));
        var after = await ReadPutAsync(fixture, id, action);
        Assert.NotEqual(version, after["rowVersion"]!.GetValue<string>());
        Assert.Equal("Política editada", after["name"]!.GetValue<string>());
        foreach (var pair in put.Where(pair => pair.Key is not "rowVersion" and not "name" and not "status"))
            Assert.True(JsonNode.DeepEquals(pair.Value, after[pair.Key]), pair.Key);
        Assert.Equal("Inactive", after["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["name"] = "Obsoleta" })));
        if (!action)
        {
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route + "/update", put.ToJsonString()));
            var connectorVersion = after["rowVersion"]!.GetValue<string>();
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(connectorVersion, new() { ["status"] = "Active" })));
            var active = await ReadPutAsync(fixture, id, action);
            Assert.Equal("Active", active["status"]!.GetValue<string>());
            connectorVersion = active["rowVersion"]!.GetValue<string>();
            // Nulo explícito elimina sólo el filtro de Conector; no cambia otras dimensiones.
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(connectorVersion, new() { ["connectorId"] = null })));
            var reconfigured = await ReadPutAsync(fixture, id, action);
            Assert.Null(reconfigured["connectorId"]);
            Assert.Equal("Inactive", reconfigured["status"]!.GetValue<string>());
            var globalVersion = reconfigured["rowVersion"]!.GetValue<string>();
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
                Patch(globalVersion, new() { ["status"] = "Active" })));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(globalVersion,
                new() { ["status"] = "Active", ["confirmGlobalScope"] = true })));
            var global = await ReadPutAsync(fixture, id, action);
            Assert.Equal("Active", global["status"]!.GetValue<string>());
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route,
                Patch(global["rowVersion"]!.GetValue<string>(), new() { ["status"] = "Inactive" })));
        }
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Put, route.Replace(id.ToString(), Guid.NewGuid().ToString()), after.ToJsonString()));
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
        var audits = await verify.AuditLogs.ToListAsync();
        Assert.NotEmpty(audits);
        Assert.Contains("requestedProperties", JsonSerializer.Serialize(audits, Json), StringComparison.OrdinalIgnoreCase);
        if (!action) Assert.Equal("Inactive", (await verify.AccessGovernancePolicies.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task BothPoliciesRollBackOnAuditFailureAndRemainSeparate()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var action in new[] { false, true })
        {
            var id = await SeedAsync(fixture, action);
            var before = await ReadPutAsync(fixture, id, action);
            await using (var db = fixture.CreateContext())
            {
                var patch = JsonSerializer.SerializeToElement(new { rowVersion = before["rowVersion"]!.GetValue<string>(), changes = new { name = "No confirmado" } });
                await Assert.ThrowsAsync<InvalidOperationException>(() => action
                    ? Actions(db, new FailingAudit()).PatchActionGovernancePolicyAsync(id, patch)
                    : Access(db, new FailingAudit()).PatchAsync(id, patch));
            }
            Assert.True(JsonNode.DeepEquals(before, await ReadPutAsync(fixture, id, action)));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GlobalSettingsUseTheirOwnVersionIncludingAbsenceFalseAndRollback()
    {
        SysUser? readUser = null;
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddScoped<IUserNotificationCenterService>(provider =>
                new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), new PolicyReader(readUser!)))
        };
        await fixture.InitializeAsync();
        var policyId = await SeedAsync(fixture, true);
        var policyBefore = await ReadPutAsync(fixture, policyId, true);
        readUser = await SeedActionReaderAsync(fixture);
        await fixture.StartAsync(provider => new AccessChangeTasksController(Actions(provider.GetRequiredService<SataxisDbContext>()), null!));
        const string route = "/api/accesschangetasks/actiongovernance/settings";
        var version = Convert.ToBase64String(LogicalResourceVersion.Encode(0));
        var put = JsonSerializer.Serialize(new { rowVersion = version, allowRequesterSelfApproval = false });
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Put, route, put));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, put));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.True(HttpStatusCode.OK == await fixture.SendAsync(HttpMethod.Put, route, put), fixture.LastResponseBody);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, "{\"allowRequesterSelfApproval\":true}"));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["policies"] = new JsonArray() })));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["allowRequesterSelfApproval"] = true })));
        var current = JsonNode.Parse(await fixture.Client.GetStringAsync("/api/accesschangetasks/actiongovernance"))!;
        var secondVersion = current["rowVersion"]!.GetValue<string>();
        Assert.NotEqual(version, secondVersion);
        Assert.True(current["allowRequesterSelfApproval"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, put));
        await using (var db = fixture.CreateContext())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Actions(db, new FailingAudit()).UpdateActionGovernanceSettingsAsync(new()
                { RowVersion = Convert.FromBase64String(secondVersion), AllowRequesterSelfApproval = false }));
        }
        var unchanged = JsonNode.Parse(await fixture.Client.GetStringAsync("/api/accesschangetasks/actiongovernance"))!;
        Assert.Equal(secondVersion, unchanged["rowVersion"]!.GetValue<string>());
        Assert.True(unchanged["allowRequesterSelfApproval"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(secondVersion, new() { ["allowRequesterSelfApproval"] = false })));
        var after = JsonNode.Parse(await fixture.Client.GetStringAsync("/api/accesschangetasks/actiongovernance"))!;
        Assert.False(after["allowRequesterSelfApproval"]!.GetValue<bool>());
        Assert.True(JsonNode.DeepEquals(policyBefore, await ReadPutAsync(fixture, policyId, true)));
        await using var verify = fixture.CreateContext();
        Assert.Equal(2, await verify.AuditLogs.CountAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
    }

    private static async Task<Guid> SeedAsync(PartialUpdateSqlFixture fixture, bool action)
    {
        await using var db = fixture.CreateContext();
        if (!await db.SystemParameters.AnyAsync(value => value.Key == "SystemTimeZoneId"))
        {
            db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC", ValueType = "String", Group = "Prueba" });
            await db.SaveChangesAsync();
        }
        if (action)
        {
            var definition = ModelActionExecutionPolicies.Defaults.First();
            var value = new ActionGovernancePolicy { Code = "ACCION", Name = "Política inicial", EntityType = definition.EntityType,
                OperationType = definition.OperationType, ExecutionMode = "Governed", Status = "Inactive" };
            db.Add(value); await db.SaveChangesAsync(); return value.PublicId;
        }
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", Type = "TestData", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var policy = new AccessGovernancePolicy { Code = "ACCESO", Name = "Política inicial", ConnectorId = connector.Id,
            Status = "Active", RequiresEvidence = true, AppliesToGrant = true, AppliesToRevoke = true };
        db.Add(policy); await db.SaveChangesAsync(); return policy.PublicId;
    }

    private static async Task<JsonObject> ReadPutAsync(PartialUpdateSqlFixture fixture, Guid id, bool action)
    {
        await using var db = fixture.CreateContext();
        if (!action)
        {
            var value = await db.AccessGovernancePolicies.SingleAsync(value => value.PublicId == id);
            return (JsonObject)JsonSerializer.SerializeToNode(PutAccessGovernancePolicyRequest.From(
                await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(value)), Json)!;
        }
        var policy = await db.ActionGovernancePolicies.SingleAsync(value => value.PublicId == id);
        return (JsonObject)JsonSerializer.SerializeToNode(new PutActionGovernancePolicyRequest
        {
            RowVersion = policy.RowVersion, Code = policy.Code, Name = policy.Name, EntityType = policy.EntityType,
            OperationType = policy.OperationType, ExecutionMode = policy.ExecutionMode, Status = policy.Status,
            RequiredApprovalCount = policy.RequiredApprovalCount
        }, Json)!;
    }

    private static string Patch(string version, JsonObject changes) => new JsonObject { ["rowVersion"] = version, ["changes"] = changes }.ToJsonString();
    private static async Task<SysUser> SeedActionReaderAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "lector-politicas", DisplayName = "Administrador de políticas", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(user, role); await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        return user;
    }

    private sealed class PolicyReader(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de políticas";
        public string CorrelationId => "politicas";
        public string RequestPath => "/api/accesschangetasks";
        public string HttpMethod => "PUT";
    }

    private static AccessGovernancePolicyService Access(SataxisDbContext db, IAuditWriter? audit = null) => new(db, audit: audit ?? PartialUpdateSqlFixture.Audit(db));
    private static GovernancePolicyModelService Models(SataxisDbContext db)
    {
        var access = Access(db);
        return new(db, Actions(db), access, access, PartialUpdateSqlFixture.Audit(db));
    }
    private static AccessChangeTaskApplicationService Actions(SataxisDbContext db, IAuditWriter? audit = null) => new(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit ?? PartialUpdateSqlFixture.Audit(db));
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
