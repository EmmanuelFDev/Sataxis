using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class AgileExpirationPartialUpdateSqlTests
{
    private const string Route = "/api/accesschangetasks/agileexpirationpolicies/AgileTribe";
    private const string Absent = "AAAAAAAAAAA=";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HttpKeepsVersionsAndDistinguishesDefaultFromExplicitOverride()
    {
        var actorId = Guid.NewGuid();
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddScoped<IUserNotificationCenterService>(provider =>
                new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), new NotificationActor(actorId)))
        };
        await fixture.InitializeAsync();
        Guid sourceId;
        await using (var db = fixture.CreateContext())
        {
            var source = new AgileTribe { Code = "TR", Name = "Tribu" };
            db.AddRange(source, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            var actor = PartialUpdateSqlFixture.CurrentUser();
            var user = new SysUser { PublicId = actorId, Username = actor.Username,
                Email = "politicas-vencimiento@example.invalid", IsActive = true };
            var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador de prueba" };
            db.AddRange(user, role);
            await db.SaveChangesAsync();
            db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
            await db.SaveChangesAsync(); sourceId = source.PublicId;
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new AccessChangeTasksController(null!, new AgileExpirationService(db, PartialUpdateSqlFixture.Audit(db)));
        });
        var put = Put(Absent);
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Put, Route, put));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, Route, put));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var firstWrite = await fixture.SendAsync(HttpMethod.Put, Route, put);
        Assert.True(firstWrite == HttpStatusCode.OK, $"HTTP {(int)firstWrite}: {fixture.LastResponseBody}");
        Assert.Equal(Absent, await Version(fixture));
        foreach (var field in new[] { "rowVersion", "policy", "noticeDays", "graceDays" })
        {
            var missing = JsonNode.Parse(put)!.AsObject(); missing.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, Route, missing.ToJsonString()));
        }
        foreach (var changes in new[] { "{}", "{\"sourceId\":null}", "{\"policy\":null}", "{\"policy\":\"Otro\"}",
                     "{\"noticeDays\":366}", "{\"graceDays\":-1}", "{\"graceDays\":1,\"GraceDays\":2}" })
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, Route, Patch(Absent, changes)));
        await using (var db = fixture.CreateContext())
        {
            Assert.False(await db.SystemParameters.AnyAsync(x => x.Key.StartsWith("AgileExpirationPolicy:")));
            Assert.Empty(await db.AuditLogs.ToListAsync());
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, Route, Patch(Absent, "{\"noticeDays\":0}")));
        var current = await Version(fixture);
        Assert.NotEqual(Absent, current);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, Route, put));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, Route, Patch(current, "{\"noticeDays\":0}")));
        Assert.Equal(current, await Version(fixture));

        var overrideRoute = Route + "/" + sourceId;
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Patch, overrideRoute, Patch(Absent, "{\"noticeDays\":0}")));
        // Crear una excepción con los valores predeterminados es una escritura explícita, no un no-op.
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, overrideRoute, put));
        var overrideVersion = await Version(fixture, sourceId);
        Assert.NotEqual(Absent, overrideVersion);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, overrideRoute, put));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, overrideRoute, Patch(overrideVersion, "{\"graceDays\":0}")));
        Assert.Equal(current, await Version(fixture));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, Route + "/" + Guid.NewGuid(), put));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, Route.Replace("AgileTribe", "AgileGuild"), put));
        await using var verify = fixture.CreateContext();
        Assert.Equal(3, await verify.AuditLogs.CountAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AuditFailureRollsBackInitialPolicyAndDoesNotChangeItsVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => new AgileExpirationService(db, new FailingAudit()).UpdatePolicyAsync(
                "AgileRole", null, new PutAgileExpirationPolicyRequest { RowVersion = LogicalResourceVersion.Encode(0),
                    Policy = "Automatic", NoticeDays = 0, GraceDays = 0 }));
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.SystemParameters.ToListAsync());
        Assert.All(await new AgileExpirationService(verify).GetPoliciesAsync(), policy => Assert.Equal(Absent, Convert.ToBase64String(policy.RowVersion)));
    }

    private static string Put(string version) => JsonSerializer.Serialize(new { rowVersion = version, policy = "ReviewBeforeExpiration", noticeDays = 15, graceDays = 3 });
    private static string Patch(string version, string changes) => "{\"rowVersion\":\"" + version + "\",\"changes\":" + changes + "}";
    private static async Task<string> Version(PartialUpdateSqlFixture fixture, Guid? sourceId = null)
    {
        var values = JsonNode.Parse(await fixture.Client.GetStringAsync("/api/accesschangetasks/agileexpirationpolicies"))!.AsArray();
        return values.Single(x => x!["sourceType"]!.GetValue<string>() == "AgileTribe"
            && x["sourceId"]?.GetValue<Guid>() == sourceId)!["rowVersion"]!.GetValue<string>();
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
    private sealed class NotificationActor(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public string Username => "prueba-contratos";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1"; public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "prueba-contratos"; public string RequestPath => "/api"; public string HttpMethod => "PATCH";
    }
}
